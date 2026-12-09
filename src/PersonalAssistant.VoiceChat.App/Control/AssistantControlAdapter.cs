using System.IO;
using System.Windows.Threading;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Projects;

namespace PersonalAssistant.VoiceChat.App.Control;

/// <summary>The local control point's view of the app. Every call runs on the UI thread and goes through
/// the same properties and commands as the window, so options persist and refusals match.</summary>
public sealed class AssistantControlAdapter : IAssistantController
{
    private readonly MainViewModel _vm;
    private readonly Dispatcher _dispatcher;
    private int _nextId;

    public AssistantControlAdapter(MainViewModel vm, Dispatcher dispatcher, ControlEventLog events)
    {
        _vm = vm;
        _dispatcher = dispatcher;
        // The window reports what happened; an agent reads it with get_events.
        vm.Activity += (type, data) => events.Append(type, data);
        // Startup's run often ends before the control point is up: its failed checks are published here instead, so an
        // agent reading get_events sees them. A later run was already reported when it ended, and is not written twice.
        if (vm.ChecksRun is { } run)
            foreach (var s in run.Steps.Where(s => !s.Ok && !s.Skipped))
                events.Append("check_failed", new { id = s.Id, label = DiagnosticsLabels.For(s.Id), error = s.Error });
    }

    private Task<T> OnUi<T>(Func<T> action) => _dispatcher.InvokeAsync(action).Task;

    /// <summary>The « Vérifications » button and the agent's run_checks: the same run, whoever starts it.</summary>
    public Task<CheckResult> RunChecksAsync(CancellationToken ct) => _vm.RunChecksAsync().ContinueWith(t =>
        t.IsCompletedSuccessfully ? LineUp(t.Result) : LineUp(_vm.ChecksRun));

    private static CheckResult LineUp(DiagnosticsRun? run) => run is null
        ? new CheckResult(true, null, 0, 0, 0, "en cours", false, false, [])
        : new CheckResult(false, run.At, run.OkCount, run.FailedCount, run.SkippedCount, run.Summary, run.CanTranscribe, run.CanAnswer,
            [.. run.Steps.Select(s => new CheckLineInfo(s.Id, DiagnosticsLabels.For(s.Id), DiagnosticsLabels.Status(s), s.Ok,
                !s.Ok && !s.Skipped, s.Skipped, s.Skipped ? DiagnosticsLabels.SkippedReason(s) : s.Error, s.ElapsedMs) { Help = DiagnosticsLabels.Help(s.Id) })]);

    /// <summary>The « Journal » view's read, for an agent: same file, same redaction.</summary>
    public Task<LogResult> GetLogAsync(int lines, bool onlyErrors, CancellationToken ct) => OnUi(() =>
    {
        var path = AppLog.LogPath;
        var raw = AppLogReader.Tail(path, Math.Clamp(lines, 1, 2000));
        var secrets = LogRedaction.SecretValues(_vm.Settings);
        var shown = raw.Select(l => new LogLineInfo(LogRedaction.Redact(l, secrets), false))
            .Select(l => l with { Failed = LogFailureLines.IsFailure(l.Text) })
            .Where(l => !onlyErrors || l.Failed)
            .ToList();
        return new LogResult(path, AppLogReader.CountLines(path), shown);
    });

    public Task<ControlState> GetStateAsync(CancellationToken ct) => OnUi(() =>
    {
        _vm.RefreshMicrophones(); // microphones reports the devices Windows offers now
        return State();
    });

    public async Task<ControlState> SetOptionsAsync(ControlOptions o, CancellationToken ct)
    {
        // Check everything first: on a refusal nothing changes. A face model file is loaded before anything is applied.
        var voice = await OnUi(() => Check(o)).ConfigureAwait(false);
        if (o.FaceModel is { } faceModel)
        {
            var problem = await _dispatcher.InvokeAsync(() => _vm.TrySetFaceModelAsync(faceModel)).Task.Unwrap().ConfigureAwait(false);
            if (problem is not null) throw new ControlException(problem);
        }
        return await OnUi(() => Apply(o, voice)).ConfigureAwait(false);
    }

    private VoiceOption? Check(ControlOptions o)
    {
        if (o.ProjectsRoot is { } projectsRoot && !ProjectFolders.IsValidRoot(projectsRoot))
            throw new ControlException("projects_root must be an existing absolute directory or empty.");
        if (o.Mode is { } mode && mode != _vm.Mode && !_vm.ModeEnabled)
            throw new ControlException("mode cannot change while a recording or an answer is in progress (as in the window).");
        if (o.Chunking is { } chunking && TtsChunking.All.All(c => c.Id != chunking))
            throw new ControlException($"chunking \"{chunking}\" is not valid: use one of {string.Join(", ", TtsChunking.All.Select(c => c.Id))}.");
        if (o.Reactivity is { } reactivity && !Reactif.IsKnown(reactivity))
            throw new ControlException($"reactivity \"{reactivity}\" is not valid: use one of {string.Join(", ", Reactif.All.Select(c => c.Id))}.");
        if (o.VoiceDisplay is { } style && !VoiceDisplays.IsKnown(style))
            throw new ControlException($"voice_display \"{style}\" is not valid: use one of {string.Join(", ", VoiceDisplays.Ids)}.");
        if (o.VoiceDisplayColor is { } color && !VoiceDisplayColors.IsKnown(color))
            throw new ControlException($"voice_display_color \"{color}\" is not valid: use one of {string.Join(", ", VoiceDisplayColors.Ids)}.");
        if (o.Theme is { } theme && !ThemeChoices.IsKnown(theme))
            throw new ControlException($"theme \"{theme}\" is not valid: use one of {string.Join(", ", ThemeChoices.Ids)}.");
        if (o.Microphone is { } mic)
        {
            _vm.RefreshMicrophones(); // devices come and go: check against what Windows offers now
            if (MicrophoneChoice.Normalize(mic).Length > 0 && MicrophoneChoice.Find(mic, _vm.Microphones) is null)
                throw new ControlException(MicrophoneChoice.Unknown(mic, _vm.Microphones));
        }
        if (o.VoicesUrl is { } voicesUrl && AppSettings.NormalizeUrl(voicesUrl) is null)
            throw new ControlException($"voices_url \"{voicesUrl}\" is not valid: use an absolute http(s) address such as http://localaitools:3900.");
        VoiceOption? voice = null;
        if (o.Voice is { } wanted)
        {
            voice = _vm.Voices.FirstOrDefault(v => v.Id == wanted)
                ?? _vm.Voices.FirstOrDefault(v => string.Equals(Name(v), wanted, StringComparison.OrdinalIgnoreCase))
                ?? throw new ControlException($"voice \"{wanted}\" is not offered: use one of {string.Join(", ", _vm.Voices.Select(Name))}.");
        }
        var handsFree = o.HandsFree ?? _vm.HandsFree;
        if (o.Listening == true && !handsFree)
            throw new ControlException("listening needs hands_free on.");
        return voice;
    }

    private ControlState Apply(ControlOptions o, VoiceOption? voice)
    {
        if (o.ProjectsRoot is { } root && !_vm.TrySetProjectsRoot(root))
            throw new ControlException("projects_root must be an existing absolute directory or empty.");
        if (o.Mode is { } m) _vm.Mode = m;
        if (o.Speak is { } speak) _vm.SpeakAnswers = speak;
        if (o.Relay is { } relay) _vm.Relay = relay;
        if (o.WebSearch is { } search) _vm.WebSearch = search;
        if (o.CiteMemory is { } cite) _vm.CiteMemory = cite;
        if (o.Acknowledge is { } acknowledge) _vm.AcknowledgeEnabled = acknowledge;
        if (o.MinimizeToTray is { } minimize) _vm.MinimizeToTray = minimize;
        if (o.BrowsePages is { } browse) _vm.BrowsePages = browse;
        if (o.AutoSearch is { } auto) _vm.AutoSearch = auto;
        if (o.ShowWebView is { } showView) _vm.ShowWebView = showView;
        if (o.Notebooks is { } notebooks) _vm.Notebooks = notebooks;
        if (o.VoiceCommands is { } commands) _vm.VoiceCommandsEnabled = commands;
        if (o.Transcription is { } transcription) _vm.UseWhisper = transcription == Transcribers.Whisper;
        if (o.Conversation is { } conversation) _vm.ConversationEnabled = conversation;
        if (o.RecognizeSpeakers is { } recognize) _vm.RecognizeSpeakers = recognize;
        if (o.OfferProfiles is { } offer) _vm.OfferProfiles = offer;
        if (o.NewVoiceMode is { } newVoiceMode)
            _vm.NewVoiceMode = NewVoiceModes.Normalize(newVoiceMode)
                ?? throw new ControlException($"new_voice_mode \"{newVoiceMode}\" is not valid: use one of {string.Join(", ", NewVoiceModes.All.Select(m => m.Id))}.");
        if (o.StartupGreeting is { } greeting) _vm.StartupGreeting = greeting;
        if (o.Nudges is { } nudges) _vm.NudgesEnabled = nudges;
        if (o.ScheduledTasks is { } scheduledTasks) _vm.ScheduledTasksEnabled = scheduledTasks;
        if (o.ArchiveConversations is { } archive) _vm.ArchiveConversations = archive;
        if (o.VoiceEmotion is { } voiceEmotion) _vm.VoiceEmotion = voiceEmotion;
        if (o.AutoUpdate is { } autoUpdate) _vm.AutoUpdate = autoUpdate;
        if (o.AssistantName is { } assistantName) _vm.AssistantName = assistantName;
        if (o.AssistantSex is { } assistantSex) _vm.AssistantSex = assistantSex;
        if (o.AssistantCharacter is { } assistantCharacter) _vm.AssistantCharacter = assistantCharacter;
        if (o.AssistantTutoiement is { } tutoiement) _vm.AssistantTutoiement = tutoiement;
        if (o.Expressive is { } expressive) _vm.Expressive = expressive;
        if (o.Chunking is { } c) _vm.TtsChunkingId = c;
        if (o.Reactivity is { } reactivity) _vm.ReactivityId = reactivity;
        if (o.VoicesUrl is { } newVoicesUrl) _vm.VoicesUrl = AppSettings.NormalizeUrl(newVoicesUrl)!;
        if (voice is not null) _vm.Voice = voice.Id;
        if (o.Live is { } live) _vm.LiveEnabled = live;
        if (o.HandsFree is { } hf) _vm.HandsFree = hf;
        if (o.Face is { } face) _vm.FaceEnabled = face; // true: the head, false: the waveform
        if (o.VoiceDisplay is { } style) _vm.VoiceDisplay = VoiceDisplays.Parse(style)!; // an explicit style wins over face
        if (o.VoiceDisplayColor is { } color) _vm.VoiceDisplayColor = VoiceDisplayColors.Parse(color)!;
        if (o.Theme is { } theme) _vm.Theme = ThemeChoices.Parse(theme)!;
        if (o.Microphone is { } mic) _vm.ChosenMicrophone = MicrophoneChoice.Find(mic, _vm.Microphones)?.Id ?? ""; // checked above
        if (o.Listening is { } listening) _vm.Listening = listening;
        if (o.SideView is { } view)
        {
            if (MainViewModel.IsToolView(view)) _vm.OpenTool(view); // Outils, not the side bar
            else _vm.SetMainSideView(view);
        }
        if (o.ToolsWindow is { } tools) _vm.SetToolsWindow(tools);
        if (o.SettingsPage is { } page)
        {
            if (o.SettingsWindow == false) _vm.SelectSettingsPage(page); // chosen for next time, the window closes below
            else _vm.OpenSettingsPage(page); // opens Réglages on it
        }
        if (o.SettingsWindow is { } settings) _vm.SetSettingsWindow(settings);
        if (o.SideBar is { } sideBar) _vm.SideBarOpen = sideBar;
        if (o.HistoryPane is { } history) _vm.HistoryOpen = history;
        return State();
    }

    public Task<QuestionTicket> AskTextAsync(string question, CancellationToken ct) => OnUi(() =>
    {
        if (_vm.Mode != PipelineMode.Answer)
            throw new ControlException("Text questions need Répondre mode: set_options mode=\"answer\" first.");
        var control = NewQuestion();
        _ = _vm.ProcessTextAsync(question, control);
        return new QuestionTicket(control.Id, control.Done.Task);
    });

    public async Task<QuestionTicket> AskAudioAsync(byte[] wav, AudioInjection injection, CancellationToken ct)
    {
        float[] mono;
        int rate;
        try
        {
            (mono, rate) = await Task.Run(() => WavDecoder.Decode(wav), ct).ConfigureAwait(false);
        }
        catch (WavFormatException e)
        {
            throw new ControlException(e.Message);
        }
        return await OnUi(() =>
        {
            var control = NewQuestion();
            if (injection == AudioInjection.Recording)
            {
                if (_vm.IsRecording) throw new ControlException("A recording is in progress: stop it first.");
                _ = _vm.ProcessRecordingAsync(mono, rate, control);
            }
            else
            {
                if (_vm.VadState == VadState.Off)
                    throw new ControlException("Microphone audio needs hands-free listening on: set_options hands_free=true listening=true first.");
                _ = Task.Run(() => _vm.InjectMicrophoneAsync(mono, rate, control), CancellationToken.None);
            }
            return new QuestionTicket(control.Id, control.Done.Task);
        }).ConfigureAwait(false);
    }

    public Task<ControlState> StopAsync(CancellationToken ct) => OnUi(() =>
    {
        _vm.StopAllCommand.Execute(null);
        return State();
    });

    public Task<ControlState> RetryAsync(CancellationToken ct) => OnUi(() =>
    {
        if (_vm.TryRetry() is { } problem) throw new ControlException(problem);
        return State();
    });

    public Task<ControlSetup> SetupAsync(string action, CancellationToken ct) => OnUi(() =>
    {
        if (_vm.SetupAction(action) is { } problem) throw new ControlException(problem);
        return Setup();
    });

    public Task<string?> GetCrashReportAsync(CancellationToken ct) => OnUi(() => _vm.LatestCrashReportText());

    private ControlSetup Setup() => new()
    {
        Open = _vm.SetupOpen,
        Step = _vm.SetupStep,
        Steps = [.. _vm.SetupSteps.Select(s => new ControlSetupStep(s.Id, s.Status))],
        Done = _vm.SetupDone,
        Microphone = _vm.SetupOpen && _vm.SetupMicrophoneStep ? _vm.SetupMicState : null,
        Services = [.. _vm.SetupServices.Select(s => new ControlSetupService(s.Id, s.Status, s.Text))],
    };

    public Task<ControlState> NewConversationAsync(CancellationToken ct) => OnUi(() =>
    {
        _vm.NewConversationCommand.Execute(null);
        return State();
    });

    public Task<HistoryPage> GetHistoryAsync(int limit, CancellationToken ct) => OnUi(() => new HistoryPage
    {
        ConversationId = _vm.CurrentConversationId,
        Title = _vm.CurrentConversationTitle,
        Entries = [.. _vm.Exchanges.Take(limit).Select(e => new HistoryItem
        {
            Kind = e.IsQa ? "exchange" : "transcript", Number = e.Number, Question = e.Question, Answer = e.Answer,
            Text = e.Text, Searches = e.Searches.Searches, Turn = e.Turn, Speaker = e.SpeakerName,
            FromControl = e.FromControl, Stats = e.Stats.Stats.Server,
            HasQuestionAudio = e.QuestionAudio is not null, HasAnswerAudio = e.AnswerAudio is not null,
            Emotion = e.Stats.Stats.Server?.Emotion,
        })],
    });

    public Task<IReadOnlyList<ConversationInfo>> ListConversationsAsync(CancellationToken ct) => OnUi(() =>
    {
        IReadOnlyList<ConversationInfo> list = [.. _vm.ConversationSummaries.Select(c => new ConversationInfo
        {
            Id = c.Id, Title = c.Title, LastUsed = c.LastUsed, Exchanges = c.ExchangeCount, Current = c.Id == _vm.CurrentConversationId,
            Archived = _vm.IsArchived(c.Id),
        })];
        return list;
    });

    public Task<IReadOnlyList<ProjectInfo>> ListProjectsAsync(CancellationToken ct) => OnUi(() =>
    {
        try
        {
            IReadOnlyList<ProjectInfo> projects = [.. _vm.ControlListProjects()
                .Select(project => new ProjectInfo(project.Id, project.Name, project.Folder))];
            return projects;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            throw new ControlException(e.Message);
        }
    });

    public Task<ProjectOperationResult> CreateProjectAsync(string name, CancellationToken ct) => OnUi(() =>
    {
        var result = _vm.ControlCreateProject(name);
        return ProjectResult(result);
    });

    public Task<ProjectOperationResult> AssociateConversationAsync(string projectId, CancellationToken ct) => OnUi(() =>
    {
        var result = _vm.ControlAssociateProject(projectId);
        return ProjectResult(result);
    });

    private static ProjectOperationResult ProjectResult(MainViewModel.ProjectOperation result) =>
        new(new ProjectInfo(result.Project.Id, result.Project.Name, result.Project.Folder),
            result.ConversationId, result.DocumentPath, result.DocumentSaved);

    public Task<ControlState> OpenConversationAsync(string id, CancellationToken ct) => OnUi(() =>
    {
        RequireConversation(id);
        if (!_vm.ModeEnabled)
            throw new ControlException("A conversation cannot be opened while a recording or an answer is in progress (as in the window).");
        if (!_vm.OpenConversationById(id))
            throw new ControlException(_vm.Error ?? $"conversation \"{id}\" could not be opened.");
        return State();
    });

    public async Task<ControlState> DeleteConversationAsync(string id, CancellationToken ct)
    {
        var deleting = await OnUi(() =>
        {
            RequireConversation(id);
            if (_vm.ConversationInUse(id))
                throw new ControlException("This conversation is in use: wait for its answer, recording or replay to end.");
            if (_vm.ConversationKeptReason(id) is { } kept) throw new ControlException(kept);
            return _vm.DeleteConversationByIdAsync(id);
        }).ConfigureAwait(false);
        if (!await deleting.ConfigureAwait(false))
            throw new ControlException("The conversation was removed from the list, but its files could not be erased.");
        return await OnUi(State).ConfigureAwait(false);
    }

    public async Task<DeleteAllResult> DeleteAllConversationsAsync(CancellationToken ct)
    {
        var deleting = await OnUi(() =>
        {
            if (_vm.AnyConversationInUse)
                throw new ControlException("A conversation is in use: wait for the answer, recording or replay to end.");
            return _vm.DeleteAllConversationsNowAsync();
        }).ConfigureAwait(false);
        var (count, ok, kept) = await deleting.ConfigureAwait(false);
        if (!ok) throw new ControlException($"{count} conversations were removed from the list, but some of their files could not be erased.");
        return new DeleteAllResult(count, await OnUi(State).ConfigureAwait(false)) { Kept = kept };
    }

    private void RequireConversation(string id)
    {
        if (_vm.ConversationSummaries.All(c => c.Id != id))
            throw new ControlException($"conversation \"{id}\" is not saved: use an id from list_conversations.");
    }

    public Task<ControlState> ReplayAsync(ReplayRequest request, CancellationToken ct) => OnUi(() =>
    {
        if (request.Stop) _vm.StopReplay();
        else if ((request.All ? _vm.PlayAll() : _vm.PlayEntry(request.Entry ?? 0)) is { } problem)
            throw new ControlException(problem);
        return State();
    });

    public async Task<ControlState> RefreshVoicesAsync(CancellationToken ct)
    {
        await _dispatcher.InvokeAsync(() => _vm.LoadVoicesCommand.ExecuteAsync(null)).Task.Unwrap().ConfigureAwait(false);
        return await OnUi(() =>
        {
            var state = State();
            return _vm.VoicesError is { Length: > 0 } error ? state with { Error = error } : state;
        }).ConfigureAwait(false);
    }

    public Task<IReadOnlyList<SpeakerInfo>> ListSpeakersAsync(CancellationToken ct) => OnUi(Speakers);

    public Task<ControlState> SetActiveProfileAsync(string? id, CancellationToken ct) => OnUi(() =>
    {
        if (_vm.SetActiveProfileById(id, "control") is { } problem) throw new ControlException(problem);
        return State();
    });

    public async Task<ControlState> StartOnboardingAsync(string id, string? step, CancellationToken ct)
    {
        await OnUi(() => { RequireSpeaker(id); return 0; });
        if (await await OnUi(() => _vm.StartOnboardingAsync(id, step)) is { } problem) throw new ControlException(problem);
        return await OnUi(State);
    }

    public Task<IReadOnlyList<SpeakerInfo>> RenameSpeakerAsync(string id, string name, CancellationToken ct) => OnUi(() =>
    {
        RequireSpeaker(id);
        if (_vm.RenameSpeakerById(id, name) is { } problem) throw new ControlException(problem);
        return Speakers();
    });

    public Task<IReadOnlyList<SpeakerInfo>> SetSpeakerDetailsAsync(string id, string? about, string? sex, CancellationToken ct) => OnUi(() =>
    {
        RequireSpeaker(id);
        if (_vm.SetSpeakerDetails(id, about, sex) is { } problem) throw new ControlException(problem);
        return Speakers();
    });

    public Task<IReadOnlyList<SpeakerInfo>> DeleteSpeakerAsync(string id, CancellationToken ct) => OnUi(() =>
    {
        RequireSpeaker(id);
        if (_vm.DeleteSpeakerById(id) is { } problem) throw new ControlException(problem);
        return Speakers();
    });

    public async Task<SpeakerInfo> EnrollSpeakerAsync(string name, IReadOnlyList<byte[]> wavs, CancellationToken ct)
    {
        var recordings = new List<(float[] Mono, int Rate)>();
        for (var i = 0; i < wavs.Count; i++)
        {
            try
            {
                var wav = wavs[i];
                recordings.Add(await Task.Run(() => WavDecoder.Decode(wav), ct).ConfigureAwait(false));
            }
            catch (WavFormatException e)
            {
                throw new ControlException($"Recording {i + 1}: {e.Message}");
            }
        }
        var (id, problem) = await _dispatcher.InvokeAsync(() => _vm.EnrollFromRecordingsAsync(name, recordings)).Task.Unwrap().ConfigureAwait(false);
        if (problem is not null || id is null) throw new ControlException(problem ?? "The voice could not be added.");
        return await OnUi(() => Speakers().First(s => s.Id == id)).ConfigureAwait(false);
    }

    private IReadOnlyList<SpeakerInfo> Speakers()
    {
        if (!_vm.SpeakersAvailable) throw new ControlException(_vm.SpeakerStatus is { Length: > 0 } s ? s : "Speaker recognition is not available (or not loaded yet).");
        return [.. _vm.SpeakerList.Select(p => new SpeakerInfo(p.Id, p.Name)
        {
            About = _vm.AboutOf(p.Id), Sex = _vm.SexOf(p.Id), InServiceSince = _vm.ServiceSinceDate(p.Id),
            Onboarding = _vm.OnboardingOf(p.Id) is { } progress ? new ControlOnboardingProgress([.. progress.Done], progress.IsFinished, progress.State) : null,
        })];
    }

    private void RequireSpeaker(string id)
    {
        if (Speakers().All(s => s.Id != id))
            throw new ControlException($"voice \"{id}\" is not a recognised voice: use an id from list_speakers.");
    }

    public Task<ControlState> StartRecordingAsync(CancellationToken ct) => OnUi(() =>
    {
        if (_vm.StartRecordingFromControl() is { } problem) throw new ControlException(problem);
        return State();
    });

    public Task<QuestionTicket> StopRecordingAsync(bool send, CancellationToken ct) => OnUi(() =>
    {
        var control = NewQuestion();
        if (_vm.StopRecordingFromControl(send, control) is { } problem) throw new ControlException(problem);
        return new QuestionTicket(control.Id, control.Done.Task);
    });

    public Task<ControlState> HideWebViewAsync(CancellationToken ct) => OnUi(() =>
    {
        _vm.HideWebViewCommand.Execute(null);
        return State();
    });

    public Task<NotebookOpened> OpenNotebookAsync(string notebook, CancellationToken ct) => OnUi(() =>
    {
        var line = _vm.FindNotebook(notebook)
            ?? throw new ControlException($"notebook \"{notebook}\" is not known: use one of {string.Join(", ", _vm.KnownNotebookTitles().Select(t => $"\"{t}\""))}.");
        var opened = _vm.OpenNotebookLine(line)
            ?? throw new ControlException($"notebook \"{line.Title}\" has no NotebookLM address.");
        return new NotebookOpened(line.NotebookId!, line.Title, opened.Address, opened.Chrome);
    });

    public Task<ControlState> ShowWindowAsync(CancellationToken ct) => OnUi(() =>
    {
        _vm.ShowWindowCommand.Execute(null);
        return State();
    });

    public Task<ControlState> HideWindowAsync(CancellationToken ct) => OnUi(() =>
    {
        _vm.HideWindowCommand.Execute(null);
        return State();
    });

    public Task<IReadOnlyList<TaskInfo>> ListTasksAsync(CancellationToken ct) => OnUi(_vm.ControlTasks);

    public Task<TaskInfo> CreateTaskAsync(TaskChanges task, CancellationToken ct) => OnUi(() => _vm.ControlCreateTask(task));

    public Task<TaskInfo> UpdateTaskAsync(string id, TaskChanges changes, CancellationToken ct) => OnUi(() => _vm.ControlUpdateTask(id, changes));

    public Task<IReadOnlyList<TaskInfo>> DeleteTaskAsync(string id, CancellationToken ct) => OnUi(() => _vm.ControlDeleteTask(id));

    public Task<TaskInfo> RunTaskAsync(string id, CancellationToken ct) => OnUi(() => _vm.ControlRunTask(id));

    public Task<IReadOnlyList<TaskResultInfo>> GetTaskRunsAsync(int limit, CancellationToken ct) => OnUi(() => _vm.ControlTaskRuns(limit));

    public Task<ServerSettingsResult> GetServerSettingsAsync(CancellationToken ct) => OnUi(ServerSettings);

    public Task<ServerSettingsResult> SetServerSettingsAsync(IReadOnlyDictionary<string, string?> values, CancellationToken ct) => OnUi(() =>
    {
        if (values.Count == 0) throw new ControlException("Give at least one setting: {\"KEY\": \"value\"}, or null to reset it.");
        var errors = _vm.SaveServerSettings(values, fromWindow: false);
        if (errors.Count > 0) throw new ControlException("Nothing was saved: " + string.Join(" ", errors));
        return ServerSettings();
    });

    private ServerSettingsResult ServerSettings() => new(
        [.. _vm.ListServerSettings().Select(s => new ServerSettingInfo(s.Info.Key, s.Info.Group, s.Info.Label,
            s.Info.Kind.ToString().ToLowerInvariant(), s.Info.Secret ? null : s.Value, s.Value.Length > 0, s.Overridden, s.PendingRestart)
            { Help = s.Info.Help })],
        _vm.RestartNeeded, _vm.ServerOverridesPath);

    public async Task<ControlNudge> NudgeAsync(CancellationToken ct)
    {
        var (said, refusal) = await _dispatcher.InvokeAsync(() => _vm.NudgeNowAsync(Core.Nudges.NudgeReason.Agent)).Task.Unwrap().ConfigureAwait(false);
        if (said is null) throw new ControlException($"No relance said: {refusal}.");
        return new ControlNudge(said.Text, said.FromMemory);
    }

    public Task RestartAsync(bool greet, CancellationToken ct)
    {
        // The call answers first: the app restarts a moment later, so the agent receives its reply.
        _ = Task.Delay(TimeSpan.FromMilliseconds(250), CancellationToken.None)
            .ContinueWith(_ => _dispatcher.InvokeAsync(() => _vm.RequestRestart(greet)), TaskScheduler.Default);
        return Task.CompletedTask;
    }

    public Task QuitAsync(CancellationToken ct)
    {
        // The call answers first: the app ends a moment later, so the agent receives its reply.
        _ = Task.Delay(TimeSpan.FromMilliseconds(250), CancellationToken.None)
            .ContinueWith(_ => _dispatcher.InvokeAsync(() => _vm.QuitCommand.Execute(null)), TaskScheduler.Default);
        return Task.CompletedTask;
    }

    /// <summary>« Vérifier maintenant ».</summary>
    public async Task<UpdateCheckInfo> CheckUpdatesAsync(CancellationToken ct)
    {
        var result = await _dispatcher.InvokeAsync(_vm.CheckUpdatesAsync).Task.Unwrap().ConfigureAwait(false);
        var outcome = result.Kind switch
        {
            Core.Updates.UpdateCheckKind.UpToDate => "up_to_date",
            Core.Updates.UpdateCheckKind.Ready => "ready",
            Core.Updates.UpdateCheckKind.NotConfigured => "not_configured",
            _ => "failed",
        };
        return new UpdateCheckInfo(outcome, result.Status, result.Ready?.Version, await OnUi(State).ConfigureAwait(false));
    }

    /// <summary>« Mettre à jour »: the same start as the banner's button; the install itself waits for a quiet moment and
    /// begins after this call has answered.</summary>
    public Task<ControlState> InstallUpdateAsync(CancellationToken ct) => OnUi(() =>
    {
        if (_vm.BeginInstallUpdate() is { } refusal) throw new ControlException(refusal);
        return State();
    });

    /// <summary>« Se connecter à Google »: the window's own sign-in, joined when one is running.</summary>
    public async Task<GoogleSignInResult> GoogleSignInAsync(CancellationToken ct)
    {
        var outcome = await _dispatcher.InvokeAsync(_vm.SignInToGoogleAsync).Task.Unwrap().ConfigureAwait(false);
        return new GoogleSignInResult(outcome.Outcome, outcome.Message, await OnUi(State).ConfigureAwait(false));
    }

    /// <summary>« Annuler »: the window's own cancel.</summary>
    public async Task<GoogleSignInResult> CancelGoogleSignInAsync(CancellationToken ct)
    {
        var outcome = await _dispatcher.InvokeAsync(_vm.CancelSignInAsync).Task.Unwrap().ConfigureAwait(false);
        return new GoogleSignInResult(outcome.Outcome, outcome.Message, await OnUi(State).ConfigureAwait(false));
    }

    public Task<ControlState> SetWebViewExpandedAsync(bool expanded, CancellationToken ct) => OnUi(() =>
    {
        if (!_vm.SetWebViewExpanded(expanded)) throw new ControlException("No page is shown in the web view.");
        return State();
    });

    public Task<CommandOutcome> RunCommandAsync(string name, CancellationToken ct) => OnUi(() =>
    {
        var command = Core.Commands.VoiceCommands.ByName(name)
            ?? throw new ControlException($"Unknown command \"{name}\". Commands: {string.Join(", ", Core.Commands.VoiceCommands.All.Select(c => c.Name))}.");
        var notice = _vm.RunCommand(command, "control");
        return new CommandOutcome(command.Name, notice.StartsWith("Commande : ", StringComparison.Ordinal), notice, State());
    });

    public Task<IReadOnlyList<CommandInfo>> ListCommandsAsync(CancellationToken ct) => OnUi(() =>
        (IReadOnlyList<CommandInfo>)Core.Commands.VoiceCommands.All.Select(c =>
        {
            var trained = _vm.TrainedThreshold(c);
            return new CommandInfo(c.Name, c.Label, c.Phrases, c.TranscriptOnly ?? [], trained ?? Core.Commands.VoiceCommands.DefaultThreshold, trained is not null);
        }).ToList());

    public async Task<TrainOutcome> TrainCommandAsync(string name, IReadOnlyList<byte[]> wavs, CancellationToken ct)
    {
        var command = Core.Commands.VoiceCommands.ByName(name)
            ?? throw new ControlException($"Unknown command \"{name}\".");
        var samples = new List<float[]>();
        for (var i = 0; i < wavs.Count; i++)
        {
            try
            {
                var wav = wavs[i];
                samples.Add(await Task.Run(() =>
                {
                    var (mono, rate) = WavDecoder.Decode(wav);
                    return Resampler.Resample(mono, rate, Core.Commands.VoskCommandRecognizer.SampleRate);
                }, ct).ConfigureAwait(false));
            }
            catch (WavFormatException e)
            {
                throw new ControlException($"Recording {i + 1}: {e.Message}");
            }
        }
        await OnUi(() =>
        {
            if (!_vm.CommandModelAvailable) throw new ControlException($"The command model is unavailable: {_vm.CommandModelStatus}");
            if (_vm.IsTrainingCommands) throw new ControlException("The window's command training is open: finish it first.");
            return 0;
        }).ConfigureAwait(false);
        var trained = await Task.Run(() => _vm.TrainCommandFromSamples(command, samples), ct).ConfigureAwait(false);
        return new TrainOutcome(command.Name, trained.Ok,
            trained.Samples.Select(s => new CommandSampleInfo(s.Heard, s.Recognized, Math.Round(s.Confidence, 2))).ToList(),
            trained.Threshold, trained.Suggestions);
    }

    public Task<WebViewImage> GetWebViewAsync(CancellationToken ct) => OnUi(() =>
        _vm.WebView.Visible && _vm.WebView.CurrentJpeg is { } jpeg
            ? new WebViewImage(jpeg, _vm.WebView.Title, _vm.WebView.Url)
            : new WebViewImage(null, null, null));

    public Task<ControlState> TurnHeadAsync(double? yaw, double? pitch, bool reset, CancellationToken ct) => OnUi(() =>
    {
        _vm.TurnHead(yaw, pitch, reset);
        return State();
    });


    private ControlQuestion NewQuestion() => new($"c{Interlocked.Increment(ref _nextId)}");

    /// <summary>A voice's name without the "(Auto)" / engine suffix shown in the list.</summary>
    private static string Name(VoiceOption v)
    {
        var cut = v.Display.LastIndexOf(" (", StringComparison.Ordinal);
        return cut > 0 ? v.Display[..cut] : v.Display;
    }

    private ControlState State() => new()
    {
        Mode = _vm.Mode == PipelineMode.Answer ? "answer" : "transcribe",
        Version = MainViewModel.AppVersion,
        RestartNeeded = _vm.RestartNeeded,
        Speak = _vm.SpeakAnswers,
        Relay = _vm.Relay,
        WebSearch = _vm.WebSearch,
        CiteMemory = _vm.CiteMemory,
        Acknowledge = _vm.AcknowledgeEnabled,
        MinimizeToTray = _vm.MinimizeToTray,
        WindowVisible = _vm.WindowVisible,
        BrowsePages = _vm.BrowsePages,
        AutoSearch = _vm.AutoSearch,
        ShowWebView = _vm.ShowWebView,
        Notebooks = _vm.Notebooks,
        NotebooksAvailable = _vm.NotebooksAvailable,
        NotebooksAuth = _vm.NotebooksAuth,
        NotebooksStatus = _vm.NotebooksAvailable ? null : _vm.NotebooksStatus,
        NotebookTitles = _vm.NotebookTitles,
        PendingNotebook = _vm.PendingNotebookQuestion,
        Transcription = _vm.UseWhisper ? Transcribers.Whisper : Transcribers.Gemma,
        WhisperAvailable = _vm.WhisperAvailable,
        WebView = new WebViewState(_vm.WebView.Visible, _vm.WebView.Title, _vm.WebView.Url, _vm.WebView.Expanded),
        VoiceCommands = _vm.VoiceCommandsEnabled,
        CommandModelAvailable = _vm.CommandModelAvailable,
        CommandModelStatus = _vm.CommandModelAvailable ? null : _vm.CommandModelStatus,
        Paused = _vm.AnswerPaused,
        Asleep = _vm.Asleep,
        BrowserAvailable = _vm.BrowserAvailable,
        BrowserStatus = _vm.BrowserAvailable ? null : _vm.BrowserStatus,
        Conversation = _vm.ConversationEnabled,
        RecognizeSpeakers = _vm.RecognizeSpeakers,
        Expressive = _vm.Expressive,
        Chunking = _vm.TtsChunkingId,
        ChunkingOptions = [.. TtsChunking.All.Select(c => c.Id)],
        Reactivity = _vm.ReactivityId,
        ReactivityOptions = [.. Reactif.All.Select(c => c.Id)],
        RelayStartMs = _vm.RelayStartMs,
        EchoGainDb = _vm.EchoGainDb,
        Speculating = _vm.WillSpeculate,
        VoicesUrl = _vm.VoicesUrl,
        Voice = string.IsNullOrEmpty(_vm.Voice) ? null : _vm.Voice,
        Voices = [.. _vm.Voices.Select(v => new ControlVoice(v.Id, Name(v)))],
        Live = _vm.LiveEnabled,
        HandsFree = _vm.HandsFree,
        Face = _vm.FaceEnabled,
        VoiceDisplay = _vm.VoiceDisplay,
        VoiceDisplayOptions = VoiceDisplays.Ids,
        VoiceDisplayColor = _vm.VoiceDisplayColor,
        VoiceDisplayColorOptions = VoiceDisplayColors.Ids,
        Theme = _vm.Theme,
        ThemeOptions = ThemeChoices.Ids,
        ThemeApplied = _vm.ThemeApplied,
        Microphone = _vm.ChosenMicrophone.Length == 0 ? MicrophoneChoice.Default : _vm.ChosenMicrophone,
        Microphones = [.. _vm.Microphones.Select(m => new ControlMicrophone(m.Id, m.Name))],
        MicrophoneMissing = _vm.MicrophoneMissing,
        Listening = _vm.VadState switch { VadState.Speech => "speech", VadState.Listening => "listening", _ => "off" },
        Recording = _vm.IsRecording,
        Generating = _vm.IsProcessing,
        Speaking = _vm.IsSpeaking,
        PendingSearch = _vm.PendingSearchQuery,
        ConversationTurns = _vm.ConversationTurns,
        ConversationId = _vm.CurrentConversationId,
        CurrentProject = _vm.CurrentProject is { } project ? new ProjectInfo(project.Id, project.Name, project.Folder) : null,
        ProjectNamePending = _vm.ProjectNamePending,
        PendingProjectConversationId = _vm.PendingProjectConversationId,
        Error = string.IsNullOrEmpty(_vm.Error) ? null : _vm.Error,
        ErrorKind = _vm.CurrentError?.Kind,
        ErrorDetail = _vm.CurrentError is { Detail.Length: > 0 } card ? card.Detail : null,
        ErrorActions = _vm.CurrentError is null ? null : _vm.ErrorActionIds,
        FaceModel = _vm.FaceModelId,
        SideView = _vm.SideView,
        MainSideView = _vm.MainSideView,
        ToolsView = _vm.ToolsView,
        ToolsWindowOpen = _vm.ToolsWindowOpen,
        SettingsWindowOpen = _vm.SettingsWindowOpen,
        SettingsPage = _vm.SettingsPage,
        Suggestions = [.. _vm.VisibleSuggestions],
        Setup = Setup(),
        LastCrash = _vm.LastCrash is { } crash ? new ControlCrash(crash.Time, crash.Summary, crash.Fatal, crash.Name) : null,
        WhatsNew = _vm.WhatsNewVersion is { } whatsNew ? new ControlWhatsNew(whatsNew, _vm.WhatsNewLines) : null,
        SideBar = _vm.SideBarOpen,
        HistoryPane = _vm.HistoryOpen,
        HeadYaw = Math.Round(MainViewModel.WrapDegrees(_vm.HeadYaw), 1),
        HeadPitch = Math.Round(_vm.HeadPitch, 1),
        Replaying = !_vm.IsReplaying ? "off" : _vm.IsReplayingAll ? "all" : "entry",
        ReplayingEntry = _vm.ReplayingEntry,
        Enrolling = _vm.IsEnrolling,
        Speakers = _vm.SpeakerList.Count,
        ActiveProfileId = _vm.ActiveProfileId,
        ActiveProfileName = _vm.ActiveProfileName,
        OfferProfiles = _vm.OfferProfiles,
        NewVoiceMode = _vm.NewVoiceMode,
        NewVoiceModeOptions = [.. NewVoiceModes.All.Select(m => m.Id)],
        StartupGreeting = _vm.StartupGreeting,
        AssistantName = _vm.AssistantName,
        AssistantSex = _vm.AssistantSex,
        AssistantCharacter = _vm.AssistantCharacter,
        AssistantTutoiement = _vm.AssistantTutoiement,
        Nudges = _vm.NudgesEnabled,
        ScheduledTasks = _vm.ScheduledTasksEnabled,
        ArchiveConversations = _vm.ArchiveConversations,
        ProjectsRoot = _vm.ProjectsRoot,
        VoiceEmotion = _vm.VoiceEmotion,
        Emotion = _vm.CurrentEmotion,
        TaskCount = _vm.TaskCount,
        NextTask = _vm.ControlTaskState().Name,
        NextTaskAt = _vm.ControlTaskState().At,
        RunningTask = _vm.ControlTaskState().Running,
        NextNudgeSeconds = _vm.NextNudgeSeconds is { } next ? Math.Round(next) : null,
        Registration = _vm.ControlRegistrationInfo,
        Onboarding = _vm.ControlOnboardingInfo,
        ChecksRunning = _vm.ChecksAreRunning,
        ChecksAt = _vm.ChecksRun?.At,
        ChecksFailed = _vm.ChecksRun?.FailedCount ?? 0,
        ChecksFailedNames = [.. _vm.ChecksRun?.Steps.Where(s => !s.Ok && !s.Skipped).Select(s => DiagnosticsLabels.For(s.Id)) ?? []],
        AutoUpdate = _vm.AutoUpdate,
        UpdateReady = _vm.UpdateReadyVersion,
        UpdateLastCheck = _vm.UpdateLastCheck,
        UpdateStatus = _vm.UpdateStatus,
        UpdateInstalling = _vm.UpdateInstalling,
    };
}
