using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Projects;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Records what the tools asked for; refuses what the window would refuse.</summary>
internal sealed class FakeController : IAssistantController
{
    public ControlState State = new()
    {
        Mode = "answer", Chunking = "sentences", ChunkingOptions = ["sentences", "first-rest", "whole"],
        Reactivity = "equilibre", ReactivityOptions = ["rapide", "equilibre", "qualite"], Acknowledge = true, MinimizeToTray = true, WindowVisible = true,
        Voice = "v1", Voices = [new ControlVoice("v1", "female-standard"), new ControlVoice("v2", "Male-standard")],
        Listening = "off", Relay = true, Speak = true, FaceModel = "female", SideView = "conversations", MainSideView = "conversations", ToolsView = "server", SideBar = true, HistoryPane = true,
        Face = true, VoiceDisplay = "face", VoiceDisplayOptions = ["face", "eye", "orb", "ring", "waveform"],
        VoiceDisplayColor = "auto", VoiceDisplayColorOptions = ["auto", "red", "amber", "blue", "violet", "green"],
        Theme = "system", ThemeOptions = ["system", "dark", "light"], ThemeApplied = "dark",
        Suggestions = [Suggestions.Story, Suggestions.Dinner, Suggestions.Rainbow, Suggestions.Day],
        Microphones = [new ControlMicrophone("{0.0.1.00000000}.{aaa}", "Micro (Realtek)"), new ControlMicrophone("{0.0.1.00000000}.{bbb}", "Casque (Razer Barracuda X)")],
    };
    /// <summary>What get_state reports after a run: the app fills these from its last DiagnosticsRun.</summary>
    public bool ChecksRunning;
    public int ChecksFailed;
    public IReadOnlyList<string> ChecksFailedNames = [];
    public readonly List<string> Calls = [];
    public readonly List<ProjectInfo> ProjectList = [];
    public readonly HashSet<string> ExistingProjectFolders = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, string> ProjectAssociations = [];
    public ControlOptions? LastOptions;
    public byte[]? LastWav;
    public AudioInjection? LastInjection;
    public TaskCompletionSource<QuestionResult> Answer = new();

    public Task<ControlState> GetStateAsync(CancellationToken ct)
    {
        Calls.Add("state");
        return Task.FromResult(State with { ChecksRunning = ChecksRunning, ChecksFailed = ChecksFailed, ChecksFailedNames = ChecksFailedNames });
    }

    public Task<ControlState> SetOptionsAsync(ControlOptions options, CancellationToken ct)
    {
        Calls.Add("options");
        if (options.ProjectsRoot is { } root && !ProjectFolders.IsValidRoot(root))
            throw new ControlException("projects_root must be an existing absolute directory or empty.");
        if (options.Voice is { } v && State.Voices.All(x => x.Id != v && x.Name != v))
            throw new ControlException($"voice \"{v}\" is not offered.");
        var devices = State.Microphones.Select(m => new CaptureDevice(m.Id, m.Name)).ToList();
        string? mic = null;
        if (options.Microphone is { } m)
            mic = MicrophoneChoice.Normalize(m) is { Length: 0 } ? MicrophoneChoice.Default
                : MicrophoneChoice.Find(m, devices)?.Id ?? throw new ControlException(MicrophoneChoice.Unknown(m, devices));
        if (mic is not null) State = State with { Microphone = mic, MicrophoneMissing = false };
        LastOptions = options;
        if (options.ProjectsRoot is { } projectsRoot) State = State with { ProjectsRoot = projectsRoot };
        State = State with { Relay = options.Relay ?? State.Relay, CiteMemory = options.CiteMemory ?? State.CiteMemory, MinimizeToTray = options.MinimizeToTray ?? State.MinimizeToTray, Acknowledge = options.Acknowledge ?? State.Acknowledge, BrowsePages = options.BrowsePages ?? State.BrowsePages,
            AutoSearch = options.AutoSearch ?? State.AutoSearch, ShowWebView = options.ShowWebView ?? State.ShowWebView, Notebooks = options.Notebooks ?? State.Notebooks,
            VoiceCommands = options.VoiceCommands ?? State.VoiceCommands, Transcription = options.Transcription ?? State.Transcription,
            Reactivity = options.Reactivity ?? State.Reactivity, VoicesUrl = options.VoicesUrl ?? State.VoicesUrl,
            OfferProfiles = options.OfferProfiles ?? State.OfferProfiles, NewVoiceMode = options.NewVoiceMode ?? State.NewVoiceMode, StartupGreeting = options.StartupGreeting ?? State.StartupGreeting,
            AssistantName = options.AssistantName is { } an ? (an.Length > 0 ? an : "Georges") : State.AssistantName,
            AssistantSex = options.AssistantSex ?? State.AssistantSex, AssistantCharacter = options.AssistantCharacter ?? State.AssistantCharacter,
            AssistantTutoiement = options.AssistantTutoiement ?? State.AssistantTutoiement };
        if (options.Nudges is { } nudges) State = State with { Nudges = nudges, NextNudgeSeconds = nudges ? 600 : null };
        if (options.ScheduledTasks is { } scheduled) State = State with { ScheduledTasks = scheduled };
        if (options.ArchiveConversations is { } archive) State = State with { ArchiveConversations = archive };
        if (options.VoiceEmotion is { } voiceEmotion) State = State with { VoiceEmotion = voiceEmotion };
        if (options.SideView is { } sv)
        {
            // The three tools open Outils and select the tool; the rest navigates the side bar (the app does the same).
            if (sv is "server" or "diagnostics" or "journal" or "about") State = State with { SideView = sv, ToolsView = sv, ToolsWindowOpen = true };
            else if (sv == "settings") State = State with { SettingsWindowOpen = true }; // the Réglages window; the side bar stays
            else State = State with { SideView = sv, MainSideView = sv };
        }
        if (options.ToolsWindow is { } tw) State = State with { ToolsWindowOpen = tw };
        if (options.SettingsPage is { } page) State = State with { SettingsPage = page, SettingsWindowOpen = options.SettingsWindow ?? true };
        if (options.SettingsWindow is { } sw) State = State with { SettingsWindowOpen = sw };
        if (options.AutoUpdate is { } autoUpdate) State = State with { AutoUpdate = autoUpdate };
        var display = options.VoiceDisplay ?? (options.Face is { } face ? VoiceDisplays.ForFaceOption(face) : State.VoiceDisplay);
        State = State with { VoiceDisplay = display, Face = display == VoiceDisplays.Face, VoiceDisplayColor = options.VoiceDisplayColor ?? State.VoiceDisplayColor };
        if (options.Theme is { } theme) State = State with { Theme = theme, ThemeApplied = theme == "light" ? "light" : "dark" }; // « système » is dark here
        return Task.FromResult(State);
    }

    /// <summary>Why the next nudge is refused (null: it is said).</summary>
    public string? NudgeRefusal;

    /// <summary>The version check_updates finds (null: up to date).</summary>
    public string? PublishedUpdate;
    public bool UpdatesConfigured = true;

    public Task<UpdateCheckInfo> CheckUpdatesAsync(CancellationToken ct)
    {
        Calls.Add("check-updates");
        if (!UpdatesConfigured)
        {
            State = State with { UpdateStatus = "GITHUB_UPDATE_TOKEN manque dans .env" };
            return Task.FromResult(new UpdateCheckInfo("not_configured", State.UpdateStatus, null, State));
        }
        State = State with { UpdateReady = PublishedUpdate, UpdateStatus = PublishedUpdate is { } v ? $"Version {v} prête" : "À jour", UpdateLastCheck = DateTimeOffset.UnixEpoch };
        return Task.FromResult(new UpdateCheckInfo(PublishedUpdate is null ? "up_to_date" : "ready", State.UpdateStatus!, PublishedUpdate, State));
    }

    /// <summary>What the next google_sign_in gives; a gate holds it so a second call can join.</summary>
    public string SignInOutcomeNext = "restored";
    public TaskCompletionSource? SignInGate;
    private Task<GoogleSignInResult>? _signIn;

    private readonly Lock _signInLock = new();

    public Task<GoogleSignInResult> GoogleSignInAsync(CancellationToken ct)
    {
        lock (_signInLock) // the window runs it on its UI thread; the fake gets concurrent calls
        {
            if (_signIn is { IsCompleted: false } running) return running;
            Calls.Add("google-sign-in");
            return _signIn = SignInCore();
        }
    }

    private bool _signInCancelled;

    private async Task<GoogleSignInResult> SignInCore()
    {
        _signInCancelled = false;
        State = State with { NotebooksAuth = "signing_in" };
        if (SignInGate is { } gate) await gate.Task;
        var outcome = _signInCancelled ? "cancelled" : SignInOutcomeNext;
        State = State with { NotebooksAuth = outcome == "restored" ? "ok" : "expired" };
        return new GoogleSignInResult(outcome, outcome == "restored" ? "Connexion Google rétablie" : "refusé", State);
    }

    public async Task<GoogleSignInResult> CancelGoogleSignInAsync(CancellationToken ct)
    {
        Task<GoogleSignInResult>? running;
        lock (_signInLock) running = _signIn is { IsCompleted: false } r ? r : null;
        Calls.Add("google-sign-in-cancel");
        if (running is null) return new GoogleSignInResult("none_running", "Aucune connexion Google en cours.", State);
        _signInCancelled = true;
        SignInGate?.TrySetResult();
        return await running;
    }

    public Task<ControlState> InstallUpdateAsync(CancellationToken ct)
    {
        if (State.UpdateReady is null) throw new ControlException("aucune mise à jour prête");
        Calls.Add("install-update");
        State = State with { UpdateInstalling = true };
        return Task.FromResult(State);
    }

    // ---- scheduled tasks
    public List<TaskInfo> TaskList =
    [
        new("memory-check", "Vérifier la mémoire", "memory_check", "Relit les conversations du jour.",
            new TaskScheduleInfo("daily", "23:30", null, [], null, "chaque jour à 23 h 30"), null, true, false, "2026-12-06T23:30:00", null),
    ];

    public Task<IReadOnlyList<TaskInfo>> ListTasksAsync(CancellationToken ct)
    {
        Calls.Add("list_tasks");
        return Task.FromResult<IReadOnlyList<TaskInfo>>(TaskList);
    }

    public Task<TaskInfo> CreateTaskAsync(TaskChanges task, CancellationToken ct)
    {
        Calls.Add($"create_task:{task.Name}:{task.Schedule}:{task.Time}:{task.Person}");
        if (task.Schedule == "weekdays" && task.Days is not { Count: > 0 }) throw new ControlException("Il faut au moins un jour de la semaine (lun à dim).");
        var created = new TaskInfo("t" + (TaskList.Count + 1), task.Name!, "instruction", task.Instruction!,
            new TaskScheduleInfo(task.Schedule!, task.Time!, task.Date, task.Days ?? [], task.Hours, "chaque jour"), string.IsNullOrEmpty(task.Person) ? null : task.Person,
            task.Enabled ?? true, false, "2026-12-07T09:00:00", null);
        TaskList.Add(created);
        return Task.FromResult(created);
    }

    public Task<TaskInfo> UpdateTaskAsync(string id, TaskChanges changes, CancellationToken ct)
    {
        Calls.Add($"update_task:{id}:{changes.Name}:{changes.Enabled}");
        var at = TaskList.FindIndex(t => t.Id == id);
        if (at < 0) throw new ControlException($"No task has the id \"{id}\": use one from list_tasks.");
        TaskList[at] = TaskList[at] with { Name = changes.Name ?? TaskList[at].Name, Enabled = changes.Enabled ?? TaskList[at].Enabled };
        return Task.FromResult(TaskList[at]);
    }

    public Task<IReadOnlyList<TaskInfo>> DeleteTaskAsync(string id, CancellationToken ct)
    {
        Calls.Add("delete_task:" + id);
        if (id == "memory-check") throw new ControlException("La vérification de la mémoire ne peut pas être supprimée.");
        TaskList.RemoveAll(t => t.Id == id);
        return Task.FromResult<IReadOnlyList<TaskInfo>>(TaskList);
    }

    public Task<TaskInfo> RunTaskAsync(string id, CancellationToken ct)
    {
        Calls.Add("run_task:" + id);
        if (State.Generating) throw new ControlException("The app is not quiet (generating): wait, then call again.");
        return Task.FromResult(TaskList.First(t => t.Id == id) with { Running = true });
    }

    public Task<IReadOnlyList<TaskResultInfo>> GetTaskRunsAsync(int limit, CancellationToken ct)
    {
        Calls.Add("get_task_runs:" + limit);
        return Task.FromResult<IReadOnlyList<TaskResultInfo>>([new TaskResultInfo(1, "Vérifier la mémoire — 6 déc. 23:30", "2026-12-06T23:30:00", "Rien à corriger.")]);
    }

    public Task<ControlNudge> NudgeAsync(CancellationToken ct)
    {
        Calls.Add("nudge");
        if (NudgeRefusal is { } why) throw new ControlException($"No relance said: {why}.");
        return Task.FromResult(new ControlNudge("Alors, ton imprimante 3D, elle tourne bien ?", true));
    }

    public Task<ControlState> SetActiveProfileAsync(string? id, CancellationToken ct)
    {
        Calls.Add("profile:" + (id ?? "guest"));
        if (id is not null && SpeakerList.All(x => x.Id != id)) throw new ControlException($"No voice has the id \"{id}\".");
        State = State with { ActiveProfileId = id, ActiveProfileName = id is null ? null : SpeakerList.First(x => x.Id == id).Name };
        return Task.FromResult(State);
    }

    public Task<QuestionTicket> AskTextAsync(string question, CancellationToken ct)
    {
        Calls.Add("text:" + question);
        return Task.FromResult(new QuestionTicket("q1", Answer.Task));
    }

    public Task<QuestionTicket> AskAudioAsync(byte[] wav, AudioInjection injection, CancellationToken ct)
    {
        Calls.Add("audio");
        LastWav = wav;
        LastInjection = injection;
        return Task.FromResult(new QuestionTicket("q2", Answer.Task));
    }

    public Task<ControlState> StopAsync(CancellationToken ct) { Calls.Add("stop"); return Task.FromResult(State); }
    public Task<ControlState> NewConversationAsync(CancellationToken ct) { Calls.Add("new"); return Task.FromResult(State); }
    public string? CrashReportText;

    public Task<string?> GetCrashReportAsync(CancellationToken ct) => Task.FromResult(CrashReportText);

    public readonly PersonalAssistant.VoiceChat.Core.Setup.SetupFlow Flow = new();

    public Task<ControlSetup> SetupAsync(string action, CancellationToken ct)
    {
        var refused = action switch
        {
            "open" => Flow.Open(), "next" => Flow.Next(), "back" => Flow.Back(), "skip" => Flow.Skip(),
            "finish" => Flow.Finish(), "close" => Flow.Close(), _ => Flow.IsOpen ? null : "« Mise en route » is not open: use open first.",
        };
        if (refused is not null) throw new ControlException(refused);
        Calls.Add("setup:" + action);
        var setup = new ControlSetup
        {
            Open = Flow.IsOpen, Step = Flow.Step, Steps = [.. Flow.Steps.Select(s => new ControlSetupStep(s, Flow.StatusOf(s)))],
            Done = State.Setup.Done || !Flow.IsOpen,
        };
        State = State with { Setup = setup };
        return Task.FromResult(setup);
    }

    public Task<ControlState> RetryAsync(CancellationToken ct)
    {
        if (State.Error is null) throw new ControlException("There is nothing to retry: no error card is shown.");
        if (State.ErrorActions?.Contains("retry") != true) throw new ControlException($"The error card ({State.ErrorKind}) has no « Réessayer »: there is nothing to repeat.");
        Calls.Add("retry");
        State = State with { Error = null, ErrorKind = null, ErrorDetail = null, ErrorActions = null };
        return Task.FromResult(State);
    }

    public Task<HistoryPage> GetHistoryAsync(int limit, CancellationToken ct)
    {
        Calls.Add($"history:{limit}");
        return Task.FromResult(new HistoryPage
        {
            ConversationId = "c1", Title = "Q",
            Entries = [new HistoryItem { Kind = "exchange", Number = 1, Question = "Q", Answer = "A", FromControl = true, HasQuestionAudio = true, Emotion = State.Emotion }],
        });
    }

    public Task<IReadOnlyList<ConversationInfo>> ListConversationsAsync(CancellationToken ct)
    {
        Calls.Add("conversations");
        IReadOnlyList<ConversationInfo> list =
        [
            new ConversationInfo { Id = "c2", Title = "Récente", Exchanges = 1, Current = true, LastUsed = new DateTimeOffset(2026, 11, 21, 10, 0, 0, TimeSpan.Zero) },
            new ConversationInfo { Id = "c1", Title = "Ancienne", Exchanges = 3, Archived = State.ArchiveConversations, LastUsed = new DateTimeOffset(2026, 11, 20, 10, 0, 0, TimeSpan.Zero) },
        ];
        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<ProjectInfo>> ListProjectsAsync(CancellationToken ct)
    {
        Calls.Add("list_projects");
        return Task.FromResult<IReadOnlyList<ProjectInfo>>(ProjectList.ToArray());
    }

    public Task<ProjectOperationResult> CreateProjectAsync(string name, CancellationToken ct)
    {
        Calls.Add("create_project:" + name);
        if (string.IsNullOrWhiteSpace(State.ProjectsRoot) || !ProjectFolders.IsValidRoot(State.ProjectsRoot))
            throw new ControlException("projects_root is not configured or is not an existing absolute directory.");
        var folder = Path.Combine(State.ProjectsRoot, name);
        if (ExistingProjectFolders.Contains(folder) || ProjectList.Any(project => string.Equals(project.Folder, folder, StringComparison.OrdinalIgnoreCase)))
            throw new ControlException($"The project folder already exists: {folder}");
        var conversationId = State.ConversationId ?? "c2";
        if (ProjectAssociations.TryGetValue(conversationId, out var current))
            throw new ControlException($"This conversation already belongs to project \"{current}\".");
        var project = new ProjectInfo("p" + (ProjectList.Count + 1), name, folder);
        ProjectList.Add(project);
        ProjectAssociations.Add(conversationId, project.Id);
        return Task.FromResult(new ProjectOperationResult(project, conversationId, Path.Combine(folder, ".personalassistant", "conversations", "conversation-" + conversationId + ".md"), true));
    }

    public Task<ProjectOperationResult> AssociateConversationAsync(string projectId, CancellationToken ct)
    {
        Calls.Add("associate_conversation:" + projectId);
        var project = ProjectList.FirstOrDefault(item => item.Id == projectId)
            ?? throw new ControlException($"Project \"{projectId}\" is not known: use list_projects.");
        var conversationId = State.ConversationId ?? "c2";
        if (ProjectAssociations.TryGetValue(conversationId, out var current))
            throw new ControlException($"This conversation already belongs to project \"{current}\".");
        ProjectAssociations.Add(conversationId, project.Id);
        return Task.FromResult(new ProjectOperationResult(project, conversationId, Path.Combine(project.Folder, ".personalassistant", "conversations", "conversation-" + conversationId + ".md"), true));
    }

    public ReplayRequest? LastReplay;
    public (double? Yaw, double? Pitch, bool Reset)? LastTurn;
    public IReadOnlyList<byte[]>? LastEnrollment;
    public List<SpeakerInfo> SpeakerList =
    [
        new("s1", "Marie") { Onboarding = new ControlOnboardingProgress(["about"], false, "paused") },
        new("s2", "Paul"),
    ];

    public Task<ControlState> OpenConversationAsync(string id, CancellationToken ct)
    {
        Calls.Add("open:" + id);
        if (id != "c1" && id != "c2") throw new ControlException($"conversation \"{id}\" is not saved.");
        if (State.Generating) throw new ControlException("A conversation cannot be opened while an answer is in progress.");
        State = State with { ConversationId = id };
        return Task.FromResult(State);
    }

    public Task<ControlState> DeleteConversationAsync(string id, CancellationToken ct)
    {
        Calls.Add("delete:" + id);
        return Task.FromResult(State);
    }

    public Task<DeleteAllResult> DeleteAllConversationsAsync(CancellationToken ct)
    {
        Calls.Add("delete_all");
        if (State.Generating) throw new ControlException("A conversation is in use: wait for the answer, recording or replay to end.");
        return Task.FromResult(new DeleteAllResult(2, State));
    }

    public Task<ControlState> ReplayAsync(ReplayRequest request, CancellationToken ct)
    {
        Calls.Add("replay");
        if (request.Entry == 9) throw new ControlException("Entry 9 has no saved audio.");
        LastReplay = request;
        return Task.FromResult(State);
    }

    public Task<ControlState> RefreshVoicesAsync(CancellationToken ct) { Calls.Add("voices"); return Task.FromResult(State); }

    public Task<IReadOnlyList<SpeakerInfo>> ListSpeakersAsync(CancellationToken ct)
    {
        Calls.Add("speakers");
        return Task.FromResult<IReadOnlyList<SpeakerInfo>>(SpeakerList);
    }

    public Task<IReadOnlyList<SpeakerInfo>> RenameSpeakerAsync(string id, string name, CancellationToken ct)
    {
        Calls.Add($"rename:{id}:{name}");
        if (SpeakerList.Any(x => x.Name == name)) throw new ControlException($"Le prénom « {name} » est déjà utilisé.");
        SpeakerList = [.. SpeakerList.Select(x => x.Id == id ? x with { Name = name } : x)];
        return Task.FromResult<IReadOnlyList<SpeakerInfo>>(SpeakerList);
    }

    public Task<ControlState> StartOnboardingAsync(string id, string? step, CancellationToken ct)
    {
        Calls.Add($"onboarding:{id}:{step ?? "<first>"}");
        var who = SpeakerList.FirstOrDefault(x => x.Id == id) ?? throw new ControlException($"voice \"{id}\" is not a recognised voice: use an id from list_speakers.");
        State = State with
        {
            ActiveProfileId = id, ActiveProfileName = who.Name,
            Onboarding = new ControlOnboarding(id, who.Name, step ?? "about", step is "commands" ? "Dis « stop » (1/2)" : "Tu es un homme ou une femme ?"),
        };
        return Task.FromResult(State);
    }

    public Task<IReadOnlyList<SpeakerInfo>> SetSpeakerDetailsAsync(string id, string? about, string? sex, CancellationToken ct)
    {
        Calls.Add($"details:{id}:{about ?? "<keep>"}:{sex ?? "<keep>"}");
        if (SpeakerList.All(x => x.Id != id)) throw new ControlException($"voice \"{id}\" is not a recognised voice: use an id from list_speakers.");
        SpeakerList = [.. SpeakerList.Select(x => x.Id != id ? x : x with
        {
            About = about is null ? x.About : about.Trim(), Sex = sex is null ? x.Sex : sex.Trim().Length == 0 ? "" : PersonalAssistant.VoiceChat.Core.Speakers.Sexes.Parse(sex)!,
        })];
        return Task.FromResult<IReadOnlyList<SpeakerInfo>>(SpeakerList);
    }

    public Task<IReadOnlyList<SpeakerInfo>> DeleteSpeakerAsync(string id, CancellationToken ct)
    {
        Calls.Add("delete-speaker:" + id);
        return Task.FromResult<IReadOnlyList<SpeakerInfo>>(SpeakerList);
    }

    public Task<SpeakerInfo> EnrollSpeakerAsync(string name, IReadOnlyList<byte[]> wavs, CancellationToken ct)
    {
        Calls.Add("enroll:" + name);
        LastEnrollment = wavs;
        return Task.FromResult(new SpeakerInfo("s3", name));
    }

    public Task<ControlState> StartRecordingAsync(CancellationToken ct)
    {
        Calls.Add("record-start");
        if (State.HandsFree) throw new ControlException("Hands-free is on.");
        return Task.FromResult(State with { Recording = true });
    }

    public Task<QuestionTicket> StopRecordingAsync(bool send, CancellationToken ct)
    {
        Calls.Add(send ? "record-stop" : "record-cancel");
        return Task.FromResult(new QuestionTicket("r1", send ? Answer.Task : Task.FromResult(new QuestionResult { Id = "r1", Status = "stopped" })));
    }

    public Task<ControlState> ShowWindowAsync(CancellationToken ct)
    {
        Calls.Add("show-window");
        State = State with { WindowVisible = true };
        return Task.FromResult(State);
    }

    public Task<ControlState> HideWindowAsync(CancellationToken ct)
    {
        Calls.Add("hide-window");
        State = State with { WindowVisible = false };
        return Task.FromResult(State);
    }

    public Task QuitAsync(CancellationToken ct)
    {
        Calls.Add("quit");
        return Task.CompletedTask;
    }

    public ServerSettingsResult Server = new([
        new ServerSettingInfo("CONTINUE_MODEL", "Modèles", "Modèle avancé", "text", "a", true, false, false),
        new ServerSettingInfo("LITELLM_API_KEY", "Connexions", "Clé LiteLLM", "secret", null, true, false, false),
    ], false, @"C:\data\settings.env");

    public Task<ServerSettingsResult> GetServerSettingsAsync(CancellationToken ct)
    {
        Calls.Add("server-settings");
        return Task.FromResult(Server);
    }

    public Task<ServerSettingsResult> SetServerSettingsAsync(IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        Calls.Add("set-server:" + string.Join(",", values.Select(kv => $"{kv.Key}={kv.Value ?? "null"}")));
        if (values.TryGetValue("RELAY_MAX_WORDS", out var v) && v == "many")
            throw new ControlException("Nothing was saved: RELAY_MAX_WORDS must be an integer (got \"many\").");
        Server = Server with { RestartNeeded = true };
        return Task.FromResult(Server);
    }

    public Task RestartAsync(bool greet, CancellationToken ct)
    {
        Calls.Add(greet ? "restart-greet" : "restart");
        return Task.CompletedTask;
    }

    public Task<ControlState> HideWebViewAsync(CancellationToken ct)
    {
        Calls.Add("hide-web-view");
        State = State with { WebView = new WebViewState(false, null, null) };
        return Task.FromResult(State);
    }

    /// <summary>The notebooks open_notebook knows (id, title).</summary>
    public List<(string Id, string Title)> NotebookList = [("n1", "Plan de rénovation"), ("ad76", "etape de gestion de projet")];

    public Task<NotebookOpened> OpenNotebookAsync(string notebook, CancellationToken ct)
    {
        Calls.Add("open-notebook:" + notebook);
        var n = NotebookList.FirstOrDefault(x => x.Id == notebook || x.Title == notebook);
        if (n.Id is null)
            throw new ControlException($"notebook \"{notebook}\" is not known: use one of {string.Join(", ", NotebookList.Select(x => $"\"{x.Title}\""))}.");
        return Task.FromResult(new NotebookOpened(n.Id, n.Title, $"https://notebooklm.google.com/notebook/{n.Id}", true));
    }

    public WebViewImage? WebViewShown { get; set; }

    public Task<CommandOutcome> RunCommandAsync(string name, CancellationToken ct)
    {
        Calls.Add("command:" + name);
        if (name == "continue" && !State.Paused) return Task.FromResult(new CommandOutcome(name, false, "Rien en pause", State));
        if (name == "pause") State = State with { Paused = true };
        if (name == "continue") State = State with { Paused = false };
        return Task.FromResult(new CommandOutcome(name, true, "Commande : " + name, State));
    }

    public Task<IReadOnlyList<CommandInfo>> ListCommandsAsync(CancellationToken ct)
    {
        Calls.Add("commands");
        IReadOnlyList<CommandInfo> list =
        [
            new("pause", "pause", ["pause", "attends"], [], 0.83, true),
            new("stop", "arrêt", ["stop", "silence"], ["arrête"], 0.85, false),
        ];
        return Task.FromResult(list);
    }

    public IReadOnlyList<byte[]>? LastTraining;

    public Task<TrainOutcome> TrainCommandAsync(string name, IReadOnlyList<byte[]> wavs, CancellationToken ct)
    {
        Calls.Add("train:" + name);
        LastTraining = wavs;
        return Task.FromResult(new TrainOutcome(name, true, [new("pause", true, 0.93), new("pause", true, 0.97)], 0.83, []));
    }

    public Task<ControlState> SetWebViewExpandedAsync(bool expanded, CancellationToken ct)
    {
        Calls.Add($"expand-web-view:{expanded}");
        if (!State.WebView.Visible) throw new ControlException("No page is shown in the web view.");
        State = State with { WebView = State.WebView with { Expanded = expanded } };
        return Task.FromResult(State);
    }

    public Task<WebViewImage> GetWebViewAsync(CancellationToken ct)
    {
        Calls.Add("get-web-view");
        return Task.FromResult(WebViewShown ?? new WebViewImage(null, null, null));
    }

    public Task<ControlState> TurnHeadAsync(double? yaw, double? pitch, bool reset, CancellationToken ct)
    {
        Calls.Add("turn");
        LastTurn = (yaw, pitch, reset);
        return Task.FromResult(State with { HeadYaw = yaw ?? 0, HeadPitch = Math.Clamp(pitch ?? 0, -35, 35) });
    }

    /// <summary>What run_checks answers; a second call while one runs reports the run in progress.</summary>
    public CheckResult Checks = new(false, new DateTimeOffset(2026, 11, 26, 14, 2, 0, TimeSpan.Zero), 7, 1, 2,
        "7 ok, 1 échoué, 2 non configuré · l'application peut transcrire et répondre", true, true,
        [
            new CheckLineInfo(CheckIds.Whisper, "Transcription Whisper", "ok", true, false, false, null, 882),
            new CheckLineInfo(CheckIds.SpeakerModel + " file", "Reconnaissance des voix (fichier)", "échoué", false, true, false,
                "modèle introuvable (C:\\app\\models\\speaker\\wespeaker.onnx)", 0),
        ]);
    public bool ChecksRunInProgress;

    public Task<CheckResult> RunChecksAsync(CancellationToken ct)
    {
        Calls.Add("run-checks");
        if (ChecksRunInProgress) return Task.FromResult(new CheckResult(true, null, 0, 0, 0, "en cours", false, false, []));
        ChecksRunning = false;
        ChecksFailed = Checks.FailedCount;
        ChecksFailedNames = [.. Checks.Steps.Where(s => s.Failed).Select(s => s.Label)];
        return Task.FromResult(Checks);
    }

    /// <summary>What get_log answers: newest first, keys already hidden.</summary>
    public LogResult Log = new(@"C:\Users\me\AppData\Local\PersonalAssistantVoiceChat\app.log", 4,
    [
        new LogLineInfo("13:25:17.443 warm-up: speaker model failed (modèle introuvable) in 8 ms", true),
        new LogLineInfo("13:25:17.440 warm-up: whisper whisper ok in 882 ms", false),
        new LogLineInfo("13:25:16.100 request with LITELLM_API_KEY=… failed with HTTP 401", true),
    ]);

    public Task<LogResult> GetLogAsync(int lines, bool onlyErrors, CancellationToken ct)
    {
        Calls.Add($"get-log:{lines}:{onlyErrors}");
        return Task.FromResult(Log with { Lines = [.. Log.Lines.Where(l => !onlyErrors || l.Failed)] });
    }
}

public sealed class ControlEventLogTests
{
    [Fact]
    public async Task Events_are_numbered_in_order_and_read_after_a_number()
    {
        var log = new ControlEventLog();
        log.Append("a");
        log.Append("b", new { x = 1 });
        log.Append("c");
        var page = await log.ReadAsync(1, 0, 100, default);
        Assert.Equal(["b", "c"], page.Events.Select(e => e.Type));
        Assert.Equal([2L, 3L], page.Events.Select(e => e.Seq));
        Assert.Equal(3, page.LastSeq);
        Assert.False(page.Missed);
        Assert.Equal(2, (await log.ReadAsync(0, 0, 2, default)).Events.Count);
    }

    [Fact]
    public async Task A_wait_is_released_by_the_next_event()
    {
        var log = new ControlEventLog();
        var read = log.ReadAsync(0, 10_000, 10, default);
        await Task.Delay(50);
        Assert.False(read.IsCompleted);
        log.Append("x");
        var page = await read.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("x", Assert.Single(page.Events).Type);
    }

    [Fact]
    public async Task A_wait_times_out_empty_and_is_capped_at_30_s()
    {
        var time = new FakeTimeProvider();
        var log = new ControlEventLog(time: time);
        var read = log.ReadAsync(0, 120_000, 10, default);
        time.Advance(TimeSpan.FromSeconds(29));
        await Task.Delay(20);
        Assert.False(read.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(2));
        var page = await read.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(page.Events);
        Assert.False(page.Missed);
    }

    [Fact]
    public async Task Evicted_events_are_reported_as_missed()
    {
        var log = new ControlEventLog(capacity: 3);
        for (var i = 0; i < 10; i++) log.Append("e" + i);
        var page = await log.ReadAsync(2, 0, 100, default);
        Assert.True(page.Missed);
        Assert.Equal([8L, 9L, 10L], page.Events.Select(e => e.Seq));
        Assert.False((await log.ReadAsync(8, 0, 100, default)).Missed);
    }

    [Fact]
    public async Task Concurrent_writers_get_unique_numbers()
    {
        var log = new ControlEventLog(capacity: 10_000);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (var i = 0; i < 500; i++) log.Append("w");
        })));
        var all = new List<ControlEvent>();
        long after = 0;
        while (true)
        {
            var page = await log.ReadAsync(after, 0, 500, default);
            if (page.Events.Count == 0) break;
            all.AddRange(page.Events);
            after = page.Events[^1].Seq;
        }
        Assert.Equal(4000, all.Count);
        Assert.Equal(Enumerable.Range(1, 4000).Select(i => (long)i), all.Select(e => e.Seq));
    }
}

public sealed class ControlServerTests : IAsyncLifetime
{
    private const string Token = "s3cret-token";
    private readonly FakeController _app = new();
    private readonly ControlEventLog _events = new();
    private readonly List<string> _log = [];
    private ControlServer _server = null!;

    public async Task InitializeAsync() =>
        _server = await ControlServer.StartAsync(0, Token, _app, _events, l => { lock (_log) _log.Add(l); });

    public async Task DisposeAsync() => await _server.DisposeAsync();

    private Task<McpClient> Connect(string token = Token) => McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
    {
        Endpoint = _server.Endpoint,
        TransportMode = HttpTransportMode.StreamableHttp,
        AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer " + token },
    }));

    private static JsonElement Json(CallToolResult r)
    {
        if (r.StructuredContent is { } s) return JsonSerializer.SerializeToElement(s);
        var text = Assert.IsType<TextContentBlock>(r.Content[0]).Text;
        return JsonDocument.Parse(text).RootElement;
    }

    private static string Text(CallToolResult r) => string.Join("", r.Content.OfType<TextContentBlock>().Select(c => c.Text));

    [Fact]
    public async Task Requests_without_the_right_token_get_401_and_reach_no_tool()
    {
        using var http = new HttpClient();
        var body = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"stop","arguments":{}}}""",
            System.Text.Encoding.UTF8, "application/json");
        var none = await http.PostAsync(_server.Endpoint, body);
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);

        using var wrong = new HttpRequestMessage(HttpMethod.Post, _server.Endpoint) { Content = body };
        wrong.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "other");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(wrong)).StatusCode);
        Assert.Empty(_app.Calls);
    }

    [Fact]
    public async Task The_right_token_lists_every_tool()
    {
        await using var client = await Connect();
        var names = (await client.ListToolsAsync()).Select(t => t.Name).Order();
        Assert.Equal(["ask_audio", "ask_text", "associate_conversation", "check_updates", "create_project", "create_task", "delete_all_conversations", "delete_conversation", "delete_speaker", "delete_task", "enroll_speaker", "expand_web_view", "get_crash_report", "get_events", "get_history", "get_log", "get_server_settings", "get_state", "get_task_runs", "get_web_view",
            "google_sign_in", "hide_web_view", "hide_window", "install_update", "list_commands", "list_conversations", "list_projects", "list_speakers", "list_tasks", "new_conversation", "nudge", "open_conversation", "open_notebook", "quit", "record", "refresh_voices",
            "rename_speaker", "replay", "restart", "retry", "run_checks", "run_command", "run_task", "set_active_profile", "set_options", "set_server_settings", "set_speaker_details", "setup", "show_window", "start_onboarding", "stop", "train_command", "turn_head", "update_task"], names);
    }

    [Fact]
    public async Task It_listens_on_loopback_only()
    {
        Assert.Equal("127.0.0.1", _server.Endpoint.Host);
        var lan = Dns.GetHostAddresses(Dns.GetHostName())
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (lan is null) return; // no other interface on this machine
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        var ex = await Assert.ThrowsAnyAsync<SocketException>(() => socket.ConnectAsync(lan, _server.Endpoint.Port));
        Assert.Equal(SocketError.ConnectionRefused, ex.SocketErrorCode);
    }

    [Fact]
    public async Task A_taken_port_throws()
    {
        await Assert.ThrowsAnyAsync<IOException>(() =>
            ControlServer.StartAsync(_server.Endpoint.Port, Token, _app, _events));
    }

    [Fact]
    public async Task Get_state_returns_the_state_without_secrets()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("get_state");
        Assert.NotEqual(true, r.IsError);
        var json = Json(r);
        Assert.Equal("answer", json.GetProperty("mode").GetString());
        Assert.Equal(2, json.GetProperty("voices").GetArrayLength());
        Assert.DoesNotContain(Token, json.GetRawText());
        Assert.Contains(_log, l => l.Contains("get_state"));
    }

    [Fact]
    public async Task Set_options_passes_only_what_was_given()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["relay"] = false, ["mode"] = "Répondre" });
        Assert.NotEqual(true, r.IsError);
        Assert.False(Json(r).GetProperty("relay").GetBoolean());
        Assert.Equal(PipelineMode.Answer, _app.LastOptions!.Mode);
        Assert.False(_app.LastOptions.Relay);
        Assert.Null(_app.LastOptions.Speak);
        Assert.Null(_app.LastOptions.Voice);
        Assert.Null(_app.LastOptions.Face);
    }

    [Fact]
    public async Task Set_options_passes_the_face_option()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["face"] = false });
        Assert.NotEqual(true, r.IsError);
        Assert.False(_app.LastOptions!.Face);
        Assert.Null(_app.LastOptions.Relay);
        var tools = await client.ListToolsAsync();
        var schema = tools.Single(t => t.Name == "set_options").JsonSchema.GetRawText();
        Assert.Contains("\"face\"", schema);
        Assert.Contains("face", ControlTools.OptionNames);
        Assert.True(Json(await client.CallToolAsync("get_state")).TryGetProperty("face", out _));
    }

    [Fact]
    public async Task Projects_root_can_be_set_refused_and_unset()
    {
        await using var client = await Connect();
        var root = Path.GetTempPath();
        var set = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["projects_root"] = root });
        Assert.NotEqual(true, set.IsError);
        Assert.Equal(root, Json(set).GetProperty("projectsRoot").GetString());
        Assert.Equal(root, _app.LastOptions!.ProjectsRoot);
        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["projects_root"] = "relative", ["relay"] = false });
        Assert.True(bad.IsError);
        Assert.Contains("projects_root", Text(bad));
        Assert.Equal(root, Json(await client.CallToolAsync("get_state")).GetProperty("projectsRoot").GetString());
        Assert.True(_app.State.Relay);
        var unset = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["projects_root"] = "" });
        Assert.Equal("", Json(unset).GetProperty("projectsRoot").GetString());
    }

    [Fact]
    public async Task Invalid_options_are_refused_with_their_name_and_change_nothing()
    {
        await using var client = await Connect();
        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["mode"] = "dictée", ["relay"] = false });
        Assert.True(bad.IsError);
        Assert.Contains("mode", Text(bad));
        Assert.DoesNotContain("options", _app.Calls);

        var voice = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice"] = "Robot" });
        Assert.True(voice.IsError);
        Assert.Contains("Robot", Text(voice));
        Assert.Null(_app.LastOptions);

        var unknown = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["relay"] = false, ["web-search"] = false });
        Assert.True(unknown.IsError);
        Assert.Contains("web-search", Text(unknown));
        Assert.Null(_app.LastOptions);
    }

    [Fact]
    public async Task Ask_text_returns_at_once_or_waits_for_the_answer()
    {
        await using var client = await Connect();
        var submitted = Json(await client.CallToolAsync("ask_text", new Dictionary<string, object?> { ["question"] = " Bonjour ? " }));
        Assert.Equal("submitted", submitted.GetProperty("status").GetString());
        Assert.Contains("text:Bonjour ?", _app.Calls);

        var waiting = client.CallToolAsync("ask_text", new Dictionary<string, object?> { ["question"] = "Et ensuite ?", ["wait"] = true }).AsTask();
        await Task.Delay(100);
        Assert.False(waiting.IsCompleted);
        _app.Answer.SetResult(new QuestionResult { Id = "q1", Status = "completed", Question = "Et ensuite ?", Answer = "Voilà.", Stats = new AnswerStats { FirstTokenMs = 321 } });
        var done = Json(await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("completed", done.GetProperty("status").GetString());
        Assert.Equal("Voilà.", done.GetProperty("answer").GetString());
        Assert.Equal(321, done.GetProperty("stats").GetProperty("firstTokenMs").GetDouble());
    }

    [Fact]
    public async Task Ask_text_refuses_an_empty_question()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("ask_text", new Dictionary<string, object?> { ["question"] = "  " });
        Assert.True(r.IsError);
        Assert.Empty(_app.Calls);
    }

    [Fact]
    public async Task Ask_audio_reads_a_file_or_base64_and_checks_its_arguments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"control-{Guid.NewGuid():N}.wav");
        await File.WriteAllBytesAsync(path, [1, 2, 3]);
        try
        {
            await using var client = await Connect();
            var r = await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["path"] = path, ["as"] = "microphone" });
            Assert.NotEqual(true, r.IsError);
            Assert.Equal([1, 2, 3], _app.LastWav);
            Assert.Equal(AudioInjection.Microphone, _app.LastInjection);

            await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["wav_base64"] = Convert.ToBase64String([9, 9]) });
            Assert.Equal([9, 9], _app.LastWav);
            Assert.Equal(AudioInjection.Recording, _app.LastInjection);

            Assert.True((await client.CallToolAsync("ask_audio", new Dictionary<string, object?>())).IsError);
            Assert.True((await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["path"] = path + ".missing" })).IsError);
            Assert.True((await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["path"] = path, ["as"] = "speaker" })).IsError);
            Assert.True((await client.CallToolAsync("ask_audio", new Dictionary<string, object?> { ["wav_base64"] = "%%%" })).IsError);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Stop_new_conversation_and_history_reach_the_app()
    {
        await using var client = await Connect();
        await client.CallToolAsync("stop");
        await client.CallToolAsync("new_conversation");
        var history = Json(await client.CallToolAsync("get_history", new Dictionary<string, object?> { ["limit"] = 5 }));
        Assert.Equal(["stop", "new", "history:5"], _app.Calls);
        Assert.Equal("c1", history.GetProperty("conversationId").GetString());
        Assert.Equal("Q", history.GetProperty("title").GetString());
        var first = history.GetProperty("entries")[0];
        Assert.True(first.GetProperty("fromControl").GetBoolean());
        Assert.True(first.GetProperty("hasQuestionAudio").GetBoolean());
        Assert.False(first.GetProperty("hasAnswerAudio").GetBoolean());
    }

    [Fact]
    public async Task List_conversations_gives_the_most_recent_first_with_the_current_one()
    {
        await using var client = await Connect();
        var result = Json(await client.CallToolAsync("list_conversations"));
        var list = result.ValueKind == JsonValueKind.Array ? result : result.GetProperty("result");
        Assert.Equal(["c2", "c1"], list.EnumerateArray().Select(c => c.GetProperty("id").GetString()));
        Assert.True(list[0].GetProperty("current").GetBoolean());
        Assert.False(list[1].GetProperty("current").GetBoolean());
        Assert.Equal(3, list[1].GetProperty("exchanges").GetInt32());
        Assert.Equal(["conversations"], _app.Calls);
    }

    [Fact]
    public async Task Open_conversation_passes_the_id_and_relays_refusals()
    {
        await using var client = await Connect();
        var ok = await client.CallToolAsync("open_conversation", new Dictionary<string, object?> { ["id"] = " c1 " });
        Assert.NotEqual(true, ok.IsError);
        Assert.Equal("c1", Json(ok).GetProperty("conversationId").GetString());

        var unknown = await client.CallToolAsync("open_conversation", new Dictionary<string, object?> { ["id"] = "zz" });
        Assert.True(unknown.IsError);
        Assert.Contains("zz", Text(unknown));

        _app.State = _app.State with { Generating = true };
        var busy = await client.CallToolAsync("open_conversation", new Dictionary<string, object?> { ["id"] = "c2" });
        Assert.True(busy.IsError);
        Assert.Contains("in progress", Text(busy));
    }

    [Fact]
    public async Task Delete_conversation_needs_confirm()
    {
        await using var client = await Connect();
        var refused = await client.CallToolAsync("delete_conversation", new Dictionary<string, object?> { ["id"] = "c1" });
        Assert.True(refused.IsError);
        Assert.Contains("confirm=true", Text(refused));
        Assert.Empty(_app.Calls);

        Assert.NotEqual(true, (await client.CallToolAsync("delete_conversation", new Dictionary<string, object?> { ["id"] = "c1", ["confirm"] = true })).IsError);
        Assert.Equal(["delete:c1"], _app.Calls);
    }

    [Fact]
    public async Task Delete_all_conversations_needs_confirm_and_gives_the_count()
    {
        await using var client = await Connect();
        var refused = await client.CallToolAsync("delete_all_conversations");
        Assert.True(refused.IsError);
        Assert.Contains("confirm=true", Text(refused));
        Assert.Empty(_app.Calls);

        var done = await client.CallToolAsync("delete_all_conversations", new Dictionary<string, object?> { ["confirm"] = true });
        Assert.NotEqual(true, done.IsError);
        Assert.Contains("\"deleted\":2", Text(done).Replace(" ", ""));
        Assert.Equal(["delete_all"], _app.Calls);

        _app.State = _app.State with { Generating = true };
        var busy = await client.CallToolAsync("delete_all_conversations", new Dictionary<string, object?> { ["confirm"] = true });
        Assert.True(busy.IsError);
        Assert.Contains("in use", Text(busy));
    }

    [Fact]
    public async Task Replay_takes_exactly_one_of_entry_all_or_stop()
    {
        await using var client = await Connect();
        await client.CallToolAsync("replay", new Dictionary<string, object?> { ["entry"] = 2 });
        Assert.Equal(new ReplayRequest(2, false, false), _app.LastReplay);
        await client.CallToolAsync("replay", new Dictionary<string, object?> { ["all"] = true });
        Assert.Equal(new ReplayRequest(null, true, false), _app.LastReplay);
        await client.CallToolAsync("replay", new Dictionary<string, object?> { ["stop"] = true });
        Assert.Equal(new ReplayRequest(null, false, true), _app.LastReplay);

        Assert.True((await client.CallToolAsync("replay", new Dictionary<string, object?>())).IsError);
        Assert.True((await client.CallToolAsync("replay", new Dictionary<string, object?> { ["entry"] = 1, ["all"] = true })).IsError);
        var noAudio = await client.CallToolAsync("replay", new Dictionary<string, object?> { ["entry"] = 9 });
        Assert.True(noAudio.IsError);
        Assert.Contains("no saved audio", Text(noAudio));
    }

    [Fact]
    public async Task Speakers_are_listed_renamed_and_deleted_with_confirm()
    {
        await using var client = await Connect();
        var list = Json(await client.CallToolAsync("list_speakers"));
        list = list.ValueKind == JsonValueKind.Array ? list : list.GetProperty("result");
        Assert.Equal(["Marie", "Paul"], list.EnumerateArray().Select(x => x.GetProperty("name").GetString()));

        Assert.NotEqual(true, (await client.CallToolAsync("rename_speaker", new Dictionary<string, object?> { ["id"] = "s1", ["name"] = "Marie-Ève" })).IsError);
        Assert.Equal("Marie-Ève", _app.SpeakerList[0].Name);
        var taken = await client.CallToolAsync("rename_speaker", new Dictionary<string, object?> { ["id"] = "s1", ["name"] = "Paul" });
        Assert.True(taken.IsError);
        Assert.Contains("déjà utilisé", Text(taken));

        Assert.True((await client.CallToolAsync("delete_speaker", new Dictionary<string, object?> { ["id"] = "s2" })).IsError);
        Assert.DoesNotContain("delete-speaker:s2", _app.Calls);
        await client.CallToolAsync("delete_speaker", new Dictionary<string, object?> { ["id"] = "s2", ["confirm"] = true });
        Assert.Contains("delete-speaker:s2", _app.Calls);
    }

    [Fact]
    public async Task The_active_profile_is_chosen_by_id_or_back_to_the_guest()
    {
        await using var client = await Connect();
        var set = Json(await client.CallToolAsync("set_active_profile", new Dictionary<string, object?> { ["id"] = "s1" }));
        Assert.Equal("s1", set.GetProperty("activeProfileId").GetString());
        Assert.Equal("Marie", set.GetProperty("activeProfileName").GetString());
        Assert.Contains("profile:s1", _app.Calls);

        var state = Json(await client.CallToolAsync("get_state"));
        Assert.Equal("s1", state.GetProperty("activeProfileId").GetString());

        var guest = Json(await client.CallToolAsync("set_active_profile"));
        Assert.False(guest.TryGetProperty("activeProfileId", out var none) && none.ValueKind != JsonValueKind.Null); // a null is left out
        Assert.Contains("profile:guest", _app.Calls);
    }

    [Fact]
    public async Task The_open_registration_is_in_the_state()
    {
        await using var client = await Connect();
        Assert.False(Json(await client.CallToolAsync("get_state")).TryGetProperty("registration", out var closed) && closed.ValueKind != JsonValueKind.Null);
        _app.State = _app.State with { Registration = new ControlRegistration("sentence", "Marie", "Un.", 1) };
        var registration = Json(await client.CallToolAsync("get_state")).GetProperty("registration");
        Assert.Equal("sentence", registration.GetProperty("step").GetString());
        Assert.Equal("Marie", registration.GetProperty("name").GetString());
        Assert.Equal("Un.", registration.GetProperty("sentence").GetString());
        Assert.Equal(1, registration.GetProperty("sentenceNumber").GetInt32());
    }

    [Fact]
    public async Task An_unknown_profile_id_is_refused_naming_it()
    {
        await using var client = await Connect();
        var bad = await client.CallToolAsync("set_active_profile", new Dictionary<string, object?> { ["id"] = "nope" });
        Assert.True(bad.IsError);
        Assert.Contains("nope", Text(bad));
    }

    [Fact]
    public async Task The_new_voice_mode_is_an_option()
    {
        Assert.Contains("new_voice_mode", ControlTools.OptionNames);
        await using var client = await Connect();
        var state = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["new_voice_mode"] = " Sentences " }));
        Assert.Equal("sentences", _app.LastOptions!.NewVoiceMode);
        Assert.Equal("sentences", state.GetProperty("newVoiceMode").GetString());

        state = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["new_voice_mode"] = "ask_name" }));
        Assert.Equal("ask_name", state.GetProperty("newVoiceMode").GetString());
    }

    [Fact]
    public async Task An_unknown_new_voice_mode_is_refused_and_nothing_changes()
    {
        await using var client = await Connect();
        var calls = _app.Calls.Count;
        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["new_voice_mode"] = "always", ["offer_profiles"] = false });
        Assert.True(bad.IsError);
        Assert.Contains("new_voice_mode", Text(bad));
        Assert.Contains("ask_name", Text(bad));
        Assert.Equal(calls, _app.Calls.Count);
    }

    [Fact]
    public async Task The_registration_offer_and_the_startup_greeting_are_options()
    {
        Assert.Contains("offer_profiles", ControlTools.OptionNames);
        Assert.Contains("startup_greeting", ControlTools.OptionNames);
        await using var client = await Connect();
        var state = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["offer_profiles"] = false, ["startup_greeting"] = false }));
        Assert.False(_app.LastOptions!.OfferProfiles);
        Assert.False(_app.LastOptions.StartupGreeting);
        Assert.False(state.GetProperty("offerProfiles").GetBoolean());
        Assert.False(state.GetProperty("startupGreeting").GetBoolean());
    }

    [Fact]
    public async Task The_assistants_identity_is_set_with_options_and_reported_in_the_state()
    {
        foreach (var name in new[] { "assistant_name", "assistant_sex", "assistant_character", "tutoiement" })
            Assert.Contains(name, ControlTools.OptionNames);
        await using var client = await Connect();
        var state = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?>
        {
            ["assistant_name"] = " Léa ", ["assistant_sex"] = "Une femme", ["assistant_character"] = "Tu es {nom}, enjouée.", ["tutoiement"] = false,
        }));
        Assert.Equal("Léa", _app.LastOptions!.AssistantName);
        Assert.Equal("femme", _app.LastOptions.AssistantSex);
        Assert.Equal("Tu es {nom}, enjouée.", _app.LastOptions.AssistantCharacter);
        Assert.False(_app.LastOptions.AssistantTutoiement);
        Assert.Equal("Léa", state.GetProperty("assistantName").GetString());
        Assert.Equal("femme", state.GetProperty("assistantSex").GetString());
        Assert.False(state.GetProperty("assistantTutoiement").GetBoolean());
        // Empty: back to the computer's name.
        var back = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["assistant_name"] = "" }));
        Assert.Equal("Georges", back.GetProperty("assistantName").GetString());
    }

    [Fact]
    public async Task An_unknown_sex_for_the_assistant_is_refused_naming_it()
    {
        await using var client = await Connect();
        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["assistant_sex"] = "autre" });
        Assert.True(bad.IsError);
        Assert.Contains("autre", Assert.IsType<TextContentBlock>(bad.Content[0]).Text);
        Assert.Contains("homme", Assert.IsType<TextContentBlock>(bad.Content[0]).Text);
    }

    [Fact]
    public async Task The_onboarding_is_started_for_a_voice_and_reported_in_the_state()
    {
        await using var client = await Connect();
        var state = Json(await client.CallToolAsync("start_onboarding", new Dictionary<string, object?> { ["id"] = "s1" }));
        Assert.Contains("onboarding:s1:<first>", _app.Calls);
        Assert.Equal("s1", state.GetProperty("activeProfileId").GetString());
        var onboarding = state.GetProperty("onboarding");
        Assert.Equal("Marie", onboarding.GetProperty("name").GetString());
        Assert.Equal("about", onboarding.GetProperty("step").GetString());
        Assert.Equal("Tu es un homme ou une femme ?", onboarding.GetProperty("question").GetString());

        var from = Json(await client.CallToolAsync("start_onboarding", new Dictionary<string, object?> { ["id"] = "s2", ["step"] = " Commands " }));
        Assert.Contains("onboarding:s2:commands", _app.Calls);
        Assert.Equal("commands", from.GetProperty("onboarding").GetProperty("step").GetString());
    }

    [Fact]
    public async Task The_onboarding_refuses_an_unknown_voice_and_an_unknown_step_naming_them()
    {
        await using var client = await Connect();
        var unknownId = await client.CallToolAsync("start_onboarding", new Dictionary<string, object?> { ["id"] = "zz" });
        Assert.True(unknownId.IsError);
        Assert.Contains("zz", Assert.IsType<TextContentBlock>(unknownId.Content[0]).Text);
        var unknownStep = await client.CallToolAsync("start_onboarding", new Dictionary<string, object?> { ["id"] = "s1", ["step"] = "hobbies" });
        Assert.True(unknownStep.IsError);
        var text = Assert.IsType<TextContentBlock>(unknownStep.Content[0]).Text;
        Assert.Contains("hobbies", text);
        Assert.Contains("about", text);
        Assert.Contains("commands", text);
        Assert.DoesNotContain(_app.Calls, c => c.StartsWith("onboarding:s1"));
        Assert.True((await client.CallToolAsync("start_onboarding", new Dictionary<string, object?> { ["id"] = " " })).IsError);
    }

    [Fact]
    public async Task A_voice_s_card_and_sex_are_set_and_listed()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_speaker_details", new Dictionary<string, object?> { ["id"] = "s1", ["about"] = " J'ai deux chats. ", ["sex"] = "femme" });
        Assert.NotEqual(true, r.IsError);
        var marie = Json(r).EnumerateArray().Single(x => x.GetProperty("id").GetString() == "s1");
        Assert.Equal("J'ai deux chats.", marie.GetProperty("about").GetString());
        Assert.Equal("femme", marie.GetProperty("sex").GetString());
        // An argument left out stays as it is.
        var again = Json(await client.CallToolAsync("set_speaker_details", new Dictionary<string, object?> { ["id"] = "s1", ["sex"] = "" }))
            .EnumerateArray().Single(x => x.GetProperty("id").GetString() == "s1");
        Assert.Equal("J'ai deux chats.", again.GetProperty("about").GetString());
        Assert.Equal("", again.GetProperty("sex").GetString());
        // An empty card clears it.
        var cleared = Json(await client.CallToolAsync("set_speaker_details", new Dictionary<string, object?> { ["id"] = "s1", ["about"] = "" }))
            .EnumerateArray().Single(x => x.GetProperty("id").GetString() == "s1");
        Assert.Equal("", cleared.GetProperty("about").GetString());
        // list_speakers reports them, and each person's onboarding progress.
        var listed = Json(await client.CallToolAsync("list_speakers", new Dictionary<string, object?>()));
        Assert.Equal(2, listed.GetArrayLength());
        var progress = listed.EnumerateArray().Single(x => x.GetProperty("id").GetString() == "s1").GetProperty("onboarding");
        Assert.Equal("about", progress.GetProperty("done")[0].GetString());
        Assert.False(progress.GetProperty("finished").GetBoolean());
        Assert.Equal("paused", progress.GetProperty("state").GetString());
        // A person who never started it has none (a null is left out of the JSON).
        var paul = listed.EnumerateArray().Single(x => x.GetProperty("id").GetString() == "s2");
        Assert.True(!paul.TryGetProperty("onboarding", out var none) || none.ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task Speaker_details_refuse_an_unknown_voice_an_unknown_sex_and_nothing_to_change()
    {
        await using var client = await Connect();
        var unknownId = await client.CallToolAsync("set_speaker_details", new Dictionary<string, object?> { ["id"] = "zz", ["about"] = "x" });
        Assert.True(unknownId.IsError);
        Assert.Contains("zz", Assert.IsType<TextContentBlock>(unknownId.Content[0]).Text);
        var unknownSex = await client.CallToolAsync("set_speaker_details", new Dictionary<string, object?> { ["id"] = "s1", ["sex"] = "autre" });
        Assert.True(unknownSex.IsError);
        Assert.Contains("autre", Assert.IsType<TextContentBlock>(unknownSex.Content[0]).Text);
        Assert.True((await client.CallToolAsync("set_speaker_details", new Dictionary<string, object?> { ["id"] = "s1" })).IsError);
        Assert.DoesNotContain(_app.Calls, c => c.StartsWith("details:s1:<keep>:<keep>"));
    }

    [Fact]
    public async Task Enroll_speaker_needs_three_recordings_of_one_kind()
    {
        await using var client = await Connect();
        string[] three = [Convert.ToBase64String([1]), Convert.ToBase64String([2]), Convert.ToBase64String([3])];
        var r = await client.CallToolAsync("enroll_speaker", new Dictionary<string, object?> { ["name"] = "Léa", ["wavs_base64"] = three });
        Assert.NotEqual(true, r.IsError);
        Assert.Equal("Léa", Json(r).GetProperty("name").GetString());
        Assert.Equal([[1], [2], [3]], _app.LastEnrollment!.Select(w => w.ToArray()));

        Assert.True((await client.CallToolAsync("enroll_speaker", new Dictionary<string, object?> { ["name"] = "Léa", ["wavs_base64"] = three[..2] })).IsError);
        Assert.True((await client.CallToolAsync("enroll_speaker", new Dictionary<string, object?> { ["name"] = "Léa" })).IsError);
        Assert.True((await client.CallToolAsync("enroll_speaker", new Dictionary<string, object?> { ["name"] = " ", ["wavs_base64"] = three })).IsError);
        Assert.True((await client.CallToolAsync("enroll_speaker", new Dictionary<string, object?>
            { ["name"] = "Léa", ["wavs_base64"] = three, ["paths"] = new[] { "a", "b", "c" } })).IsError);
        Assert.Equal(["enroll:Léa"], _app.Calls);
    }

    [Fact]
    public async Task Record_starts_stops_and_cancels()
    {
        await using var client = await Connect();
        Assert.True(Json(await client.CallToolAsync("record", new Dictionary<string, object?> { ["action"] = "start" })).GetProperty("recording").GetBoolean());
        var cancelled = Json(await client.CallToolAsync("record", new Dictionary<string, object?> { ["action"] = "cancel" }));
        Assert.Equal("cancelled", cancelled.GetProperty("status").GetString());
        var sent = Json(await client.CallToolAsync("record", new Dictionary<string, object?> { ["action"] = "stop" }));
        Assert.Equal("submitted", sent.GetProperty("status").GetString());
        Assert.Equal(["record-start", "record-cancel", "record-stop"], _app.Calls);

        Assert.True((await client.CallToolAsync("record", new Dictionary<string, object?> { ["action"] = "pause" })).IsError);
        _app.State = _app.State with { HandsFree = true };
        var handsFree = await client.CallToolAsync("record", new Dictionary<string, object?> { ["action"] = "start" });
        Assert.True(handsFree.IsError);
        Assert.Contains("Hands-free", Text(handsFree));
    }

    [Fact]
    public async Task Turn_head_checks_its_arguments()
    {
        await using var client = await Connect();
        var r = Json(await client.CallToolAsync("turn_head", new Dictionary<string, object?> { ["yaw"] = 45, ["pitch"] = 60 }));
        Assert.Equal(45, r.GetProperty("headYaw").GetDouble());
        Assert.Equal(35, r.GetProperty("headPitch").GetDouble());
        Assert.Equal((45.0, 60.0, false), _app.LastTurn);
        await client.CallToolAsync("turn_head", new Dictionary<string, object?> { ["reset"] = true });
        Assert.Equal((null, null, true), _app.LastTurn);

        Assert.True((await client.CallToolAsync("turn_head", new Dictionary<string, object?>())).IsError);
        Assert.True((await client.CallToolAsync("turn_head", new Dictionary<string, object?> { ["reset"] = true, ["yaw"] = 10 })).IsError);
    }

    [Fact]
    public async Task Google_sign_in_needs_confirm_joins_a_running_one_and_reports_the_outcome()
    {
        await using var client = await Connect();
        _app.State = _app.State with { NotebooksAuth = "expired" };
        Assert.Equal("expired", Json(await client.CallToolAsync("get_state")).GetProperty("notebooksAuth").GetString());

        var unconfirmed = await client.CallToolAsync("google_sign_in", new Dictionary<string, object?>());
        Assert.True(unconfirmed.IsError);
        Assert.Contains("confirm=true", Text(unconfirmed));
        Assert.DoesNotContain("google-sign-in", _app.Calls); // no browser opened

        _app.SignInGate = new TaskCompletionSource();
        var first = client.CallToolAsync("google_sign_in", new Dictionary<string, object?> { ["confirm"] = true }).AsTask();
        var second = client.CallToolAsync("google_sign_in", new Dictionary<string, object?> { ["confirm"] = true }).AsTask();
        await Task.Delay(200);
        _app.SignInGate.SetResult();
        var a = Json(await first);
        var b = Json(await second);
        Assert.Single(_app.Calls, c => c == "google-sign-in"); // joined, one sign-in
        Assert.Equal("restored", a.GetProperty("outcome").GetString());
        Assert.Equal("restored", b.GetProperty("outcome").GetString());
        Assert.Equal("ok", a.GetProperty("state").GetProperty("notebooksAuth").GetString());

        foreach (var outcome in new[] { "tool_missing", "cancelled", "timeout", "invalid", "not_shared", "failed" })
        {
            _app.SignInGate = null;
            _app.SignInOutcomeNext = outcome;
            var r = Json(await client.CallToolAsync("google_sign_in", new Dictionary<string, object?> { ["confirm"] = true }));
            Assert.Equal(outcome, r.GetProperty("outcome").GetString());
            Assert.Equal("expired", r.GetProperty("state").GetProperty("notebooksAuth").GetString());
        }
    }

    [Fact]
    public async Task Google_sign_in_cancel_stops_a_running_one_without_confirm_and_says_when_none_runs()
    {
        await using var client = await Connect();
        var none = Json(await client.CallToolAsync("google_sign_in", new Dictionary<string, object?> { ["cancel"] = true }));
        Assert.Equal("none_running", none.GetProperty("outcome").GetString());
        Assert.DoesNotContain("google-sign-in", _app.Calls); // nothing opened

        _app.SignInGate = new TaskCompletionSource();
        var running = client.CallToolAsync("google_sign_in", new Dictionary<string, object?> { ["confirm"] = true }).AsTask();
        await Task.Delay(200);
        var cancel = Json(await client.CallToolAsync("google_sign_in", new Dictionary<string, object?> { ["cancel"] = true }));
        Assert.Equal("cancelled", cancel.GetProperty("outcome").GetString());
        Assert.Equal("cancelled", Json(await running).GetProperty("outcome").GetString());
        Assert.Equal("expired", cancel.GetProperty("state").GetProperty("notebooksAuth").GetString());
    }

    [Fact]
    public async Task Set_options_routes_tools_to_Outils_and_keeps_the_side_bar_views()
    {
        await using var client = await Connect();
        var set = async (string name, object? value) => Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { [name] = value }));

        var state = await set("side_view", "voices");
        Assert.Equal("voices", _app.LastOptions!.SideView);
        Assert.Equal("voices", state.GetProperty("mainSideView").GetString());
        Assert.False(state.GetProperty("toolsWindowOpen").GetBoolean());

        state = await set("side_view", "Journal"); // an existing client's request
        Assert.Equal("journal", _app.LastOptions!.SideView);
        Assert.True(state.GetProperty("toolsWindowOpen").GetBoolean());
        Assert.Equal("journal", state.GetProperty("toolsView").GetString());
        Assert.Equal("journal", state.GetProperty("sideView").GetString());
        Assert.Equal("voices", state.GetProperty("mainSideView").GetString());

        state = await set("side_view", "assistant"); // independent navigation
        Assert.Equal("assistant", state.GetProperty("mainSideView").GetString());
        Assert.Equal("journal", state.GetProperty("toolsView").GetString());

        state = await set("tools_window", false);
        Assert.False(_app.LastOptions!.ToolsWindow!.Value);
        Assert.False(state.GetProperty("toolsWindowOpen").GetBoolean());
        state = await set("tools_window", false); // repeating is safe
        Assert.False(state.GetProperty("toolsWindowOpen").GetBoolean());
        state = await set("tools_window", true);
        Assert.True(state.GetProperty("toolsWindowOpen").GetBoolean());
        Assert.Equal("journal", state.GetProperty("toolsView").GetString()); // the last tool is kept
    }

    [Fact]
    public async Task Get_crash_report_says_when_there_is_none_and_gives_the_report_otherwise()
    {
        await using var client = await Connect();
        Assert.Equal("There is no crash report.", Text(await client.CallToolAsync("get_crash_report")));
        var state = Json(await client.CallToolAsync("get_state"));
        Assert.False(state.TryGetProperty("lastCrash", out var none) && none.ValueKind != System.Text.Json.JsonValueKind.Null); // none: left out

        _app.CrashReportText = "Personal Assistant Voicechat — crash report\nSummary: InvalidOperationException: boom";
        _app.State = _app.State with { LastCrash = new ControlCrash(DateTimeOffset.Now, "InvalidOperationException: boom", false, "crash-20261205-210000.txt") };
        Assert.Contains("Summary: InvalidOperationException: boom", Text(await client.CallToolAsync("get_crash_report")));
        state = Json(await client.CallToolAsync("get_state"));
        Assert.Equal("InvalidOperationException: boom", state.GetProperty("lastCrash").GetProperty("summary").GetString());
        Assert.False(state.GetProperty("lastCrash").GetProperty("fatal").GetBoolean());
    }

    [Fact]
    public async Task An_agent_walks_the_setup_and_get_state_reports_it_done()
    {
        await using var client = await Connect();
        async Task<JsonElement> Setup(string action) =>
            Json(await client.CallToolAsync("setup", new Dictionary<string, object?> { ["action"] = action }));
        var s = await Setup("open");
        Assert.True(s.GetProperty("open").GetBoolean());
        Assert.Equal("microphone", s.GetProperty("step").GetString());
        Assert.Equal(["microphone", "server", "voice", "done"], s.GetProperty("steps").EnumerateArray().Select(x => x.GetProperty("id").GetString()));
        await Setup("next");
        await Setup("skip");
        s = await Setup("next");
        Assert.Equal("done", s.GetProperty("step").GetString());
        Assert.Equal("skipped", s.GetProperty("steps")[1].GetProperty("status").GetString());
        s = await Setup("finish");
        Assert.False(s.GetProperty("open").GetBoolean());
        var state = Json(await client.CallToolAsync("get_state"));
        Assert.True(state.GetProperty("setup").GetProperty("done").GetBoolean());
    }

    [Fact]
    public async Task Setup_refuses_back_on_the_first_step_and_unknown_actions()
    {
        await using var client = await Connect();
        await client.CallToolAsync("setup", new Dictionary<string, object?> { ["action"] = "open" });
        var back = await client.CallToolAsync("setup", new Dictionary<string, object?> { ["action"] = "back" });
        Assert.True(back.IsError);
        Assert.Contains("first step", Text(back));
        var bad = await client.CallToolAsync("setup", new Dictionary<string, object?> { ["action"] = "jump" });
        Assert.True(bad.IsError);
        Assert.Contains("open, next, back", Text(bad));
    }

    [Fact]
    public async Task Get_state_lists_the_sample_questions_of_the_empty_conversation()
    {
        await using var client = await Connect();
        var state = Json(await client.CallToolAsync("get_state"));
        var samples = state.GetProperty("suggestions").EnumerateArray().Select(s => s.GetString()!).ToList();
        Assert.Equal(4, samples.Count);
        Assert.DoesNotContain(samples, s => s.Contains("carnet", StringComparison.OrdinalIgnoreCase));
        await client.CallToolAsync("ask_text", new Dictionary<string, object?> { ["question"] = samples[0] });
        Assert.Contains("text:" + samples[0], _app.Calls);
    }

    [Fact]
    public async Task Set_options_opens_Reglages_on_a_page_and_side_view_settings_keeps_the_side_bar()
    {
        await using var client = await Connect();
        var set = async (string name, object? value) => Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { [name] = value }));
        Assert.Contains("settings_window", ControlTools.OptionNames);
        Assert.Contains("settings_page", ControlTools.OptionNames);

        var state = Json(await client.CallToolAsync("get_state"));
        Assert.False(state.GetProperty("settingsWindowOpen").GetBoolean());
        Assert.Equal("listening", state.GetProperty("settingsPage").GetString());

        await set("side_view", "voices");
        state = await set("side_view", "settings");
        Assert.True(state.GetProperty("settingsWindowOpen").GetBoolean());
        Assert.Equal("voices", state.GetProperty("mainSideView").GetString());

        state = await set("settings_page", " Web ");
        Assert.Equal("web", _app.LastOptions!.SettingsPage);
        Assert.Equal("web", state.GetProperty("settingsPage").GetString());
        Assert.True(state.GetProperty("settingsWindowOpen").GetBoolean());

        state = await set("settings_window", false);
        Assert.False(_app.LastOptions!.SettingsWindow!.Value);
        Assert.False(state.GetProperty("settingsWindowOpen").GetBoolean());
        Assert.Equal("web", state.GetProperty("settingsPage").GetString()); // the page is kept

        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["settings_page"] = "voix" });
        Assert.True(bad.IsError);
        Assert.Contains("listening, answer, web, appearance, updates", Text(bad));
    }

    [Fact]
    public async Task Set_options_passes_face_model_and_layout_and_checks_the_view()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?>
            { ["face_model"] = " male ", ["side_view"] = "Settings", ["side_bar"] = true, ["history_pane"] = false });
        Assert.NotEqual(true, r.IsError);
        Assert.Equal("male", _app.LastOptions!.FaceModel);
        Assert.Equal("settings", _app.LastOptions.SideView);
        Assert.True(_app.LastOptions.SideBar);
        Assert.False(_app.LastOptions.HistoryPane);

        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["side_view"] = "explorer" });
        Assert.True(bad.IsError);
        Assert.Contains("explorer", Text(bad));
        Assert.True((await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["face_model"] = "" })).IsError);

        var state = Json(await client.CallToolAsync("get_state"));
        foreach (var field in new[] { "faceModel", "sideView", "sideBar", "historyPane", "headYaw", "headPitch", "replaying", "enrolling", "speakers" })
            Assert.True(state.TryGetProperty(field, out _), field);
    }

    [Fact]
    public async Task Get_state_reports_the_app_version()
    {
        _app.State = _app.State with { Version = "0.1.2" };
        await using var client = await Connect();
        Assert.Equal("0.1.2", Json(await client.CallToolAsync("get_state")).GetProperty("version").GetString());
    }

    [Fact]
    public async Task Set_options_passes_cite_memory_and_get_state_reports_it()
    {
        await using var client = await Connect();
        Assert.False(Json(await client.CallToolAsync("get_state")).GetProperty("citeMemory").GetBoolean());
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["cite_memory"] = true });
        Assert.NotEqual(true, r.IsError);
        Assert.True(_app.LastOptions!.CiteMemory);
        Assert.Null(_app.LastOptions.Relay);
        Assert.True(Json(r).GetProperty("citeMemory").GetBoolean());
        Assert.Contains("cite_memory", ControlTools.OptionNames);

        _app.LastOptions = null;
        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["cite_memory"] = "peut-être" });
        Assert.True(bad.IsError);
        Assert.Null(_app.LastOptions);
    }

    [Fact]
    public async Task Set_options_passes_acknowledge_and_get_state_reports_it()
    {
        await using var client = await Connect();
        Assert.True(Json(await client.CallToolAsync("get_state")).GetProperty("acknowledge").GetBoolean()); // on by default
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["acknowledge"] = false });
        Assert.NotEqual(true, r.IsError);
        Assert.False(_app.LastOptions!.Acknowledge);
        Assert.Null(_app.LastOptions.CiteMemory);
        Assert.False(Json(r).GetProperty("acknowledge").GetBoolean());
        Assert.Contains("acknowledge", ControlTools.OptionNames);

        r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["acknowledge"] = true });
        Assert.True(Json(r).GetProperty("acknowledge").GetBoolean());

        _app.LastOptions = null;
        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["acknowledge"] = "souvent" });
        Assert.True(bad.IsError); // not a boolean: refused before it reaches the app
        Assert.Null(_app.LastOptions); // unchanged
    }

    [Fact]
    public async Task Set_options_passes_browse_pages_and_get_state_reports_it()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["browse_pages"] = true });
        Assert.NotEqual(true, r.IsError);
        Assert.True(_app.LastOptions!.BrowsePages);
        Assert.Null(_app.LastOptions.CiteMemory);
        var state = Json(r);
        Assert.True(state.GetProperty("browsePages").GetBoolean());
        Assert.True(state.TryGetProperty("browserAvailable", out _));
        Assert.Contains("browse_pages", ControlTools.OptionNames);
    }

    [Fact]
    public async Task Set_options_passes_transcription_and_get_state_reports_it()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["transcription"] = " Whisper " });
        Assert.NotEqual(true, r.IsError);
        Assert.Equal("whisper", _app.LastOptions!.Transcription);
        Assert.Equal("whisper", Json(r).GetProperty("transcription").GetString());
        Assert.Contains("transcription", ControlTools.OptionNames);

        r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["transcription"] = "gemma" });
        Assert.Equal("gemma", Json(r).GetProperty("transcription").GetString());

        _app.LastOptions = null;
        Assert.True((await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["transcription"] = "vosk" })).IsError);
        Assert.Null(_app.LastOptions);
    }

    [Fact]
    public async Task Set_options_changes_the_voices_url_and_refuses_an_empty_or_malformed_one()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voices_url"] = " http://100.105.126.85:3900/ " });
        Assert.NotEqual(true, r.IsError);
        Assert.Equal("http://100.105.126.85:3900", _app.LastOptions!.VoicesUrl); // checked and without its trailing slash
        Assert.Equal("http://100.105.126.85:3900", Json(r).GetProperty("voicesUrl").GetString());
        Assert.Contains("voices_url", ControlTools.OptionNames);

        _app.LastOptions = null;
        foreach (var bad in new[] { "", "   ", "localaitools:3900", "ftp://x" })
        {
            var refused = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voices_url"] = bad });
            Assert.True(refused.IsError, $"\"{bad}\" should be refused");
            Assert.Contains("voices_url", Text(refused));
        }
        Assert.Null(_app.LastOptions); // nothing changed
        Assert.Equal("http://100.105.126.85:3900", Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>())).GetProperty("voicesUrl").GetString());
    }

    [Fact]
    public async Task Set_options_passes_reactivity_and_get_state_reports_it()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["reactivity"] = " Rapide " });
        Assert.NotEqual(true, r.IsError);
        Assert.Equal("rapide", _app.LastOptions!.Reactivity);
        Assert.Equal("rapide", Json(r).GetProperty("reactivity").GetString());
        Assert.Contains("reactivity", ControlTools.OptionNames);

        r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["reactivity"] = "qualite" });
        Assert.Equal("qualite", Json(r).GetProperty("reactivity").GetString());
        Assert.Equal(["rapide", "equilibre", "qualite"],
            Json(r).GetProperty("reactivityOptions").EnumerateArray().Select(e => e.GetString()!).ToArray());

        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["reactivity"] = "turbo" });
        Assert.True(bad.IsError);
        Assert.Contains("reactivity", Text(bad));
    }

    [Fact]
    public async Task Set_options_chooses_the_voice_display_and_its_colour_and_get_state_reports_them()
    {
        await using var client = await Connect();
        Assert.Contains("voice_display", ControlTools.OptionNames);
        Assert.Contains("voice_display_color", ControlTools.OptionNames);

        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice_display"] = " Orbe ", ["voice_display_color"] = "VIOLET" });
        Assert.NotEqual(true, r.IsError);
        Assert.Equal("orb", _app.LastOptions!.VoiceDisplay); // the tool hands the adapter the canonical id
        Assert.Equal("violet", _app.LastOptions.VoiceDisplayColor);
        var state = Json(r);
        Assert.Equal("orb", state.GetProperty("voiceDisplay").GetString());
        Assert.Equal("violet", state.GetProperty("voiceDisplayColor").GetString());
        Assert.False(state.GetProperty("face").GetBoolean());
        Assert.Equal(["face", "eye", "orb", "ring", "waveform"], state.GetProperty("voiceDisplayOptions").EnumerateArray().Select(e => e.GetString()!));
        Assert.Equal(["auto", "red", "amber", "blue", "violet", "green"], state.GetProperty("voiceDisplayColorOptions").EnumerateArray().Select(e => e.GetString()!));

        var oeil = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice_display"] = "œil" });
        Assert.NotEqual(true, oeil.IsError);
        Assert.Equal("eye", _app.LastOptions.VoiceDisplay);

        var schema = (await client.ListToolsAsync()).Single(t => t.Name == "set_options").JsonSchema.GetRawText();
        Assert.Contains("voice_display_color", schema);
    }

    [Fact]
    public async Task Set_options_refuses_an_unknown_voice_display_or_colour_naming_it_and_changes_nothing()
    {
        await using var client = await Connect();
        var style = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice_display"] = "hologram", ["relay"] = false });
        Assert.True(style.IsError);
        Assert.Contains("voice_display", Text(style));
        Assert.Contains("waveform", Text(style)); // lists what is accepted

        var colour = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice_display_color"] = "pink" });
        Assert.True(colour.IsError);
        Assert.Contains("voice_display_color", Text(colour));
        Assert.Contains("violet", Text(colour));

        Assert.DoesNotContain("options", _app.Calls); // refused before reaching the app
        Assert.True(_app.State.Relay);
        Assert.Equal("face", _app.State.VoiceDisplay);
    }

    [Fact]
    public async Task Set_options_chooses_the_microphone_by_id_or_name_and_get_state_lists_the_devices()
    {
        await using var client = await Connect();
        Assert.Contains("microphone", ControlTools.OptionNames);
        var state = Json(await client.CallToolAsync("get_state"));
        Assert.Equal("default", state.GetProperty("microphone").GetString());
        Assert.Equal(["Micro (Realtek)", "Casque (Razer Barracuda X)"], state.GetProperty("microphones").EnumerateArray().Select(m => m.GetProperty("name").GetString()!));
        Assert.False(state.GetProperty("microphoneMissing").GetBoolean());

        var byId = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["microphone"] = "{0.0.1.00000000}.{bbb}" }));
        Assert.Equal("{0.0.1.00000000}.{bbb}", byId.GetProperty("microphone").GetString());
        var byName = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["microphone"] = "micro (realtek)" }));
        Assert.Equal("{0.0.1.00000000}.{aaa}", byName.GetProperty("microphone").GetString());
        var back = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["microphone"] = "Par défaut" }));
        Assert.Equal("default", back.GetProperty("microphone").GetString());
    }

    [Fact]
    public async Task An_unknown_microphone_is_refused_naming_the_known_devices()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["microphone"] = "usb-42" });
        Assert.True(r.IsError);
        Assert.Contains("usb-42", Text(r));
        Assert.Contains("Casque (Razer Barracuda X)", Text(r));
        Assert.Contains("\"default\"", Text(r));
        Assert.Equal("default", _app.State.Microphone);
        var empty = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["microphone"] = " " });
        Assert.True(empty.IsError);
    }

    [Fact]
    public async Task Get_state_reports_the_error_card_with_its_kind_detail_and_buttons()
    {
        _app.State = _app.State with
        {
            Error = "Clé d'accès refusée. Vérifie LITELLM_API_KEY dans Outils › Serveur.", ErrorKind = "key_refused",
            ErrorDetail = "LiteLLM 401: Authentication Error", ErrorActions = ["open_server", "checks"],
        };
        await using var client = await Connect();
        var state = Json(await client.CallToolAsync("get_state"));
        Assert.Equal("key_refused", state.GetProperty("errorKind").GetString());
        Assert.Equal(["open_server", "checks"], state.GetProperty("errorActions").EnumerateArray().Select(e => e.GetString()!));
        Assert.Equal("LiteLLM 401: Authentication Error", state.GetProperty("errorDetail").GetString());
        Assert.StartsWith("Clé d'accès refusée", state.GetProperty("error").GetString());

        var refused = await client.CallToolAsync("retry");
        Assert.True(refused.IsError); // this card has no « Réessayer »
        Assert.Contains("nothing to repeat", Text(refused));
        Assert.DoesNotContain("retry", _app.Calls);
    }

    [Fact]
    public async Task Retry_repeats_the_failed_action_and_clears_the_card()
    {
        _app.State = _app.State with { Error = "Le serveur ne répond pas. Vérifie…", ErrorKind = "server_unreachable", ErrorActions = ["retry", "checks", "open_server"] };
        await using var client = await Connect();
        var r = await client.CallToolAsync("retry");
        Assert.NotEqual(true, r.IsError);
        Assert.Contains("retry", _app.Calls);
        Assert.False(Json(r).TryGetProperty("errorKind", out var kind) && kind.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public async Task Retry_with_no_error_card_is_refused_saying_there_is_nothing_to_retry()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("retry");
        Assert.True(r.IsError);
        Assert.Contains("nothing to retry", Text(r));
        Assert.Contains("retry", (await client.ListToolsAsync()).Select(t => t.Name));
    }

    [Fact]
    public async Task Set_options_chooses_the_theme_and_get_state_reports_it_with_the_theme_shown()
    {
        await using var client = await Connect();
        Assert.Contains("theme", ControlTools.OptionNames);

        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["theme"] = " Clair " });
        Assert.NotEqual(true, r.IsError);
        Assert.Equal("light", _app.LastOptions!.Theme); // the tool hands the adapter the canonical id, French label accepted
        var state = Json(r);
        Assert.Equal("light", state.GetProperty("theme").GetString());
        Assert.Equal("light", state.GetProperty("themeApplied").GetString());
        Assert.Equal(["system", "dark", "light"], state.GetProperty("themeOptions").EnumerateArray().Select(e => e.GetString()!));

        var system = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["theme"] = "SYSTEM" }));
        Assert.Equal("system", system.GetProperty("theme").GetString());
        Assert.Contains("theme", (await client.ListToolsAsync()).Single(t => t.Name == "set_options").JsonSchema.GetRawText());
    }

    [Fact]
    public async Task Set_options_refuses_an_unknown_theme_naming_it_and_the_accepted_values_and_changes_nothing()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["theme"] = "sepia", ["relay"] = false });
        Assert.True(r.IsError);
        Assert.Contains("theme", Text(r));
        Assert.Contains("sepia", Text(r));
        Assert.Contains("system, dark, light", Text(r));
        Assert.DoesNotContain("options", _app.Calls); // refused before reaching the app
        Assert.True(_app.State.Relay);
        Assert.Equal("system", _app.State.Theme);
    }

    [Fact]
    public async Task The_old_face_option_still_chooses_the_face_or_the_waveform_and_an_explicit_style_wins()
    {
        await using var client = await Connect();
        await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice_display"] = "ring" });
        Assert.Equal("ring", _app.State.VoiceDisplay);

        var on = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["face"] = true }));
        Assert.Equal("face", on.GetProperty("voiceDisplay").GetString());
        Assert.True(on.GetProperty("face").GetBoolean());

        var off = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["face"] = false }));
        Assert.Equal("waveform", off.GetProperty("voiceDisplay").GetString());
        Assert.False(off.GetProperty("face").GetBoolean());

        var both = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["face"] = true, ["voice_display"] = "eye" }));
        Assert.Equal("eye", both.GetProperty("voiceDisplay").GetString());
        Assert.False(both.GetProperty("face").GetBoolean());
    }

    [Fact]
    public async Task Set_options_turns_relances_off_and_get_state_reports_them()
    {
        await using var client = await Connect();
        Assert.Contains("nudges", ControlTools.OptionNames);
        _app.State = _app.State with { Nudges = true, NextNudgeSeconds = 42 };
        var on = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.True(on.GetProperty("nudges").GetBoolean());
        Assert.Equal(42, on.GetProperty("nextNudgeSeconds").GetDouble());

        var off = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["nudges"] = false }));
        Assert.False(_app.LastOptions!.Nudges!.Value);
        Assert.False(off.GetProperty("nudges").GetBoolean());
        Assert.False(off.TryGetProperty("nextNudgeSeconds", out _)); // none planned: left out
    }

    [Fact]
    public async Task Tasks_are_listed_created_changed_run_and_read_back()
    {
        await using var client = await Connect();
        var list = Json(await client.CallToolAsync("list_tasks", new Dictionary<string, object?>()));
        Assert.Equal("memory-check", list[0].GetProperty("id").GetString());
        Assert.Equal("23:30", list[0].GetProperty("schedule").GetProperty("time").GetString());

        var created = Json(await client.CallToolAsync("create_task", new Dictionary<string, object?>
        {
            ["name"] = "Heure à Tokyo", ["instruction"] = "Quelle heure est-il à Tokyo ?", ["schedule"] = "Daily", ["time"] = "09:00",
        }));
        Assert.Equal("t2", created.GetProperty("id").GetString());
        Assert.Contains("create_task:Heure à Tokyo:daily:09:00:", _app.Calls);

        var changed = Json(await client.CallToolAsync("update_task", new Dictionary<string, object?> { ["id"] = "t2", ["enabled"] = false }));
        Assert.False(changed.GetProperty("enabled").GetBoolean());

        var run = Json(await client.CallToolAsync("run_task", new Dictionary<string, object?> { ["id"] = "t2" }));
        Assert.True(run.GetProperty("running").GetBoolean());

        var runs = Json(await client.CallToolAsync("get_task_runs", new Dictionary<string, object?> { ["limit"] = 500 }));
        Assert.Equal("Rien à corriger.", runs[0].GetProperty("result").GetString());
        Assert.Contains("get_task_runs:50", _app.Calls); // clamped
    }

    [Fact]
    public async Task Projects_are_listed_created_and_associated_with_the_current_conversation()
    {
        await using var client = await Connect();
        var empty = Json(await client.CallToolAsync("list_projects", new Dictionary<string, object?>()));
        Assert.Empty(empty.EnumerateArray());

        var noRoot = await client.CallToolAsync("create_project", new Dictionary<string, object?> { ["name"] = "Garden" });
        Assert.True(noRoot.IsError);
        Assert.Contains("projects_root", Text(noRoot));

        var root = Path.GetTempPath();
        _app.State = _app.State with { ProjectsRoot = root, ConversationId = "c-current" };
        var existingFolder = Path.Combine(root, "AlreadyThere");
        _app.ExistingProjectFolders.Add(existingFolder);
        var existing = await client.CallToolAsync("create_project", new Dictionary<string, object?> { ["name"] = "AlreadyThere" });
        Assert.True(existing.IsError);
        Assert.Contains("already exists", Text(existing));

        var created = Json(await client.CallToolAsync("create_project", new Dictionary<string, object?> { ["name"] = "Garden" }));
        Assert.Equal("Garden", created.GetProperty("project").GetProperty("name").GetString());
        Assert.Equal("c-current", created.GetProperty("conversationId").GetString());
        Assert.True(created.GetProperty("documentSaved").GetBoolean());
        Assert.Contains("create_project:Garden", _app.Calls);

        var duplicate = await client.CallToolAsync("associate_conversation", new Dictionary<string, object?> { ["project_id"] = "p1" });
        Assert.True(duplicate.IsError);
        Assert.Contains("already belongs", Text(duplicate));

        _app.State = _app.State with { ConversationId = "c-other" };
        var associated = Json(await client.CallToolAsync("associate_conversation", new Dictionary<string, object?> { ["project_id"] = "p1" }));
        Assert.Equal("p1", associated.GetProperty("project").GetProperty("id").GetString());
        Assert.Equal("c-other", associated.GetProperty("conversationId").GetString());
        Assert.Contains("associate_conversation:p1", _app.Calls);

        var listed = Json(await client.CallToolAsync("list_projects", new Dictionary<string, object?>()));
        Assert.Equal("Garden", listed[0].GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_task_is_refused_for_its_reason_and_run_waits_for_a_quiet_app()
    {
        await using var client = await Connect();
        var weekdays = await client.CallToolAsync("create_task", new Dictionary<string, object?>
        {
            ["name"] = "Poubelles", ["instruction"] = "Rappelle-moi les poubelles.", ["schedule"] = "weekdays", ["time"] = "08:00",
        });
        Assert.True(weekdays.IsError);
        Assert.Contains("jour de la semaine", Text(weekdays));

        var unknown = await client.CallToolAsync("update_task", new Dictionary<string, object?> { ["id"] = "zz", ["name"] = "x" });
        Assert.True(unknown.IsError);
        Assert.Contains("list_tasks", Text(unknown));

        _app.State = _app.State with { Generating = true };
        var busy = await client.CallToolAsync("run_task", new Dictionary<string, object?> { ["id"] = "memory-check" });
        Assert.True(busy.IsError);
        Assert.Contains("not quiet", Text(busy));
    }

    [Fact]
    public async Task Delete_task_needs_confirm_and_the_memory_check_cannot_be_deleted()
    {
        await using var client = await Connect();
        var refused = await client.CallToolAsync("delete_task", new Dictionary<string, object?> { ["id"] = "t9" });
        Assert.True(refused.IsError);
        Assert.Contains("confirm=true", Text(refused));
        Assert.DoesNotContain(_app.Calls, c => c.StartsWith("delete_task"));

        var memory = await client.CallToolAsync("delete_task", new Dictionary<string, object?> { ["id"] = "memory-check", ["confirm"] = true });
        Assert.True(memory.IsError);
        Assert.Contains("ne peut pas être supprimée", Text(memory));
        Assert.Equal("memory-check", _app.TaskList[0].Id);
    }

    [Fact]
    public async Task Scheduled_tasks_option_is_set_and_reported()
    {
        await using var client = await Connect();
        Assert.Contains("scheduled_tasks", ControlTools.OptionNames);
        _app.State = _app.State with { ScheduledTasks = true, TaskCount = 2, NextTask = "Vérifier la mémoire", NextTaskAt = "2026-12-06T23:30:00" };
        var on = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.True(on.GetProperty("scheduledTasks").GetBoolean());
        Assert.Equal(2, on.GetProperty("taskCount").GetInt32());
        Assert.Equal("Vérifier la mémoire", on.GetProperty("nextTask").GetString());

        var off = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["scheduled_tasks"] = false }));
        Assert.False(_app.LastOptions!.ScheduledTasks!.Value);
        Assert.False(off.GetProperty("scheduledTasks").GetBoolean());
    }

    [Fact]
    public async Task Voice_emotion_option_is_set_and_the_emotion_is_reported()
    {
        await using var client = await Connect();
        Assert.Contains("voice_emotion", ControlTools.OptionNames);
        var off = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice_emotion"] = false }));
        Assert.False(_app.LastOptions!.VoiceEmotion!.Value);
        Assert.False(off.GetProperty("voiceEmotion").GetBoolean());
        var on = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice_emotion"] = true }));
        Assert.True(_app.LastOptions!.VoiceEmotion!.Value);
        Assert.True(on.GetProperty("voiceEmotion").GetBoolean());

        _app.State = _app.State with { Emotion = "compatissant" };
        var state = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.Equal("compatissant", state.GetProperty("emotion").GetString());
        var history = Json(await client.CallToolAsync("get_history", new Dictionary<string, object?>()));
        Assert.Equal("compatissant", history.GetProperty("entries")[0].GetProperty("emotion").GetString());
    }

    [Fact]
    public async Task Archive_conversations_option_is_set_and_reported()
    {
        await using var client = await Connect();
        Assert.Contains("archive_conversations", ControlTools.OptionNames);
        var on = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["archive_conversations"] = true }));
        Assert.True(_app.LastOptions!.ArchiveConversations!.Value);
        Assert.True(on.GetProperty("archiveConversations").GetBoolean());
        var list = Json(await client.CallToolAsync("list_conversations", new Dictionary<string, object?>()));
        Assert.Contains(list.EnumerateArray(), c => c.GetProperty("id").GetString() == "c1" && c.GetProperty("archived").GetBoolean());

        var off = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["archive_conversations"] = false }));
        Assert.False(_app.LastOptions!.ArchiveConversations!.Value);
        Assert.False(off.GetProperty("archiveConversations").GetBoolean());
        list = Json(await client.CallToolAsync("list_conversations", new Dictionary<string, object?>()));
        Assert.DoesNotContain(list.EnumerateArray(), c => c.GetProperty("archived").GetBoolean());
    }

    [Fact]
    public async Task Auto_update_option_is_set_and_reported()
    {
        await using var client = await Connect();
        Assert.Contains("auto_update", ControlTools.OptionNames);
        var off = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["auto_update"] = false }));
        Assert.False(_app.LastOptions!.AutoUpdate!.Value);
        Assert.False(off.GetProperty("autoUpdate").GetBoolean());
        var on = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["auto_update"] = true }));
        Assert.True(on.GetProperty("autoUpdate").GetBoolean());
    }

    [Fact]
    public async Task Check_updates_reports_the_outcome_and_the_version_ready()
    {
        await using var client = await Connect();
        var current = Json(await client.CallToolAsync("check_updates", new Dictionary<string, object?>()));
        Assert.Equal("up_to_date", current.GetProperty("outcome").GetString());
        Assert.Equal("À jour", current.GetProperty("status").GetString());

        _app.PublishedUpdate = "0.1.46";
        var ready = Json(await client.CallToolAsync("check_updates", new Dictionary<string, object?>()));
        Assert.Equal("ready", ready.GetProperty("outcome").GetString());
        Assert.Equal("0.1.46", ready.GetProperty("updateReady").GetString());
        var state = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.Equal("0.1.46", state.GetProperty("updateReady").GetString());
        Assert.Equal("Version 0.1.46 prête", state.GetProperty("updateStatus").GetString());
    }

    [Fact]
    public async Task Check_updates_reports_missing_configuration()
    {
        await using var client = await Connect();
        _app.UpdatesConfigured = false;

        var result = Json(await client.CallToolAsync("check_updates", new Dictionary<string, object?>()));
        var state = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));

        Assert.Equal("not_configured", result.GetProperty("outcome").GetString());
        Assert.Contains("GITHUB_UPDATE_TOKEN", result.GetProperty("status").GetString());
        Assert.Equal(result.GetProperty("status").GetString(), state.GetProperty("updateStatus").GetString());
    }

    [Fact]
    public async Task Install_update_needs_confirm_and_a_ready_update()
    {
        await using var client = await Connect();
        var unconfirmed = await client.CallToolAsync("install_update", new Dictionary<string, object?>());
        Assert.True(unconfirmed.IsError);
        Assert.Contains("confirm=true", Text(unconfirmed));

        var none = await client.CallToolAsync("install_update", new Dictionary<string, object?> { ["confirm"] = true });
        Assert.True(none.IsError);
        Assert.Contains("aucune mise à jour prête", Text(none));
        Assert.DoesNotContain("install-update", _app.Calls);

        _app.State = _app.State with { UpdateReady = "0.1.46" };
        var started = await client.CallToolAsync("install_update", new Dictionary<string, object?> { ["confirm"] = true });
        Assert.NotEqual(true, started.IsError);
        Assert.Contains("install-update", _app.Calls);
        Assert.True(Json(started).GetProperty("updateInstalling").GetBoolean());
    }

    [Fact]
    public async Task Nudge_says_a_relance_or_names_why_it_cannot()
    {
        await using var client = await Connect();
        Assert.Contains((await client.ListToolsAsync()).Select(t => t.Name), n => n == "nudge");

        var said = await client.CallToolAsync("nudge", new Dictionary<string, object?>());
        Assert.NotEqual(true, said.IsError);
        var json = Json(said);
        Assert.Equal("Alors, ton imprimante 3D, elle tourne bien ?", json.GetProperty("phrase").GetString());
        Assert.True(json.GetProperty("fromMemory").GetBoolean());

        _app.NudgeRefusal = "an answer is in progress";
        var refused = await client.CallToolAsync("nudge", new Dictionary<string, object?>());
        Assert.True(refused.IsError);
        Assert.Contains("an answer is in progress", Text(refused));
        Assert.Equal(2, _app.Calls.Count(c => c == "nudge"));
    }

    [Fact]
    public void The_face_option_maps_to_a_style()
    {
        Assert.Equal("face", VoiceDisplays.ForFaceOption(true));
        Assert.Equal("waveform", VoiceDisplays.ForFaceOption(false));
    }

    [Fact]
    public async Task Get_state_reports_the_relay_start_and_whether_it_speculates()
    {
        await using var client = await Connect();
        var before = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.False(before.TryGetProperty("relayStartMs", out _)); // null before the first relay answer: left out

        _app.State = _app.State with { RelayStartMs = 640.5, Speculating = false };
        var state = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.Equal(640.5, state.GetProperty("relayStartMs").GetDouble());
        Assert.False(state.GetProperty("speculating").GetBoolean());
    }

    [Fact]
    public async Task Show_and_hide_window_change_windowVisible_in_the_state()
    {
        await using var client = await Connect();
        var state = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.True(state.GetProperty("windowVisible").GetBoolean());
        Assert.True(state.GetProperty("minimizeToTray").GetBoolean()); // on by default

        var hidden = await client.CallToolAsync("hide_window", new Dictionary<string, object?>());
        Assert.NotEqual(true, hidden.IsError);
        Assert.False(Json(hidden).GetProperty("windowVisible").GetBoolean());
        Assert.Contains("hide-window", _app.Calls);

        var shown = await client.CallToolAsync("show_window", new Dictionary<string, object?>());
        Assert.True(Json(shown).GetProperty("windowVisible").GetBoolean());
        Assert.Contains("show-window", _app.Calls);
    }

    [Fact]
    public async Task Server_settings_are_listed_by_group_without_secret_values()
    {
        await using var client = await Connect();
        var all = await client.CallToolAsync("get_server_settings", new Dictionary<string, object?>());
        Assert.NotEqual(true, all.IsError);
        Assert.Contains("CONTINUE_MODEL", Text(all));
        Assert.Contains("LITELLM_API_KEY", Text(all));
        var models = await client.CallToolAsync("get_server_settings", new Dictionary<string, object?> { ["group"] = "modèles" });
        Assert.Contains("CONTINUE_MODEL", Text(models));
        Assert.DoesNotContain("LITELLM_API_KEY", Text(models));
    }

    [Fact]
    public async Task Server_settings_are_saved_reset_or_refused_with_the_window_rules()
    {
        await using var client = await Connect();
        var saved = await client.CallToolAsync("set_server_settings", new Dictionary<string, object?>
        {
            ["values"] = new Dictionary<string, object?> { ["CONTINUE_MODEL"] = "other", ["WHISPER_URL"] = null },
        });
        Assert.NotEqual(true, saved.IsError);
        Assert.Contains("set-server:CONTINUE_MODEL=other,WHISPER_URL=null", _app.Calls);
        Assert.Contains("\"restartNeeded\":true", Text(saved).Replace(" ", ""));

        var refused = await client.CallToolAsync("set_server_settings", new Dictionary<string, object?>
        {
            ["values"] = new Dictionary<string, object?> { ["RELAY_MAX_WORDS"] = "many" },
        });
        Assert.True(refused.IsError);
        Assert.Contains("RELAY_MAX_WORDS must be an integer", Text(refused));
    }

    [Fact]
    public async Task Restart_is_refused_without_confirm()
    {
        await using var client = await Connect();
        var refused = await client.CallToolAsync("restart", new Dictionary<string, object?>());
        Assert.True(refused.IsError);
        Assert.DoesNotContain("restart", _app.Calls);
        var ok = await client.CallToolAsync("restart", new Dictionary<string, object?> { ["confirm"] = true });
        Assert.NotEqual(true, ok.IsError);
        Assert.Contains("restarting", Text(ok));
        Assert.Contains("restart", _app.Calls);
    }

    [Fact]
    public async Task Restart_with_greet_starts_over_as_opening_the_app()
    {
        await using var client = await Connect();
        var ok = await client.CallToolAsync("restart", new Dictionary<string, object?> { ["confirm"] = true, ["greet"] = true });
        Assert.NotEqual(true, ok.IsError);
        Assert.Contains("restart-greet", _app.Calls);
        Assert.DoesNotContain("restart", _app.Calls);
    }

    [Fact]
    public async Task Quit_is_refused_without_confirm_and_answers_when_confirmed()
    {
        await using var client = await Connect();
        var refused = await client.CallToolAsync("quit", new Dictionary<string, object?>());
        Assert.True(refused.IsError);
        Assert.Contains("confirm", Text(refused));
        Assert.DoesNotContain("quit", _app.Calls); // the app keeps running

        var no = await client.CallToolAsync("quit", new Dictionary<string, object?> { ["confirm"] = false });
        Assert.True(no.IsError);
        Assert.DoesNotContain("quit", _app.Calls);

        var quitting = await client.CallToolAsync("quit", new Dictionary<string, object?> { ["confirm"] = true });
        Assert.NotEqual(true, quitting.IsError);
        Assert.Equal("quitting", Json(quitting).GetProperty("status").GetString()); // it answers, then the app ends
        Assert.Contains("quit", _app.Calls);
    }

    [Fact]
    public async Task Set_options_passes_minimize_to_tray_and_get_state_reports_it()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["minimize_to_tray"] = false });
        Assert.NotEqual(true, r.IsError);
        Assert.False(_app.LastOptions!.MinimizeToTray);
        Assert.Null(_app.LastOptions.Acknowledge);
        Assert.False(Json(r).GetProperty("minimizeToTray").GetBoolean());
        Assert.Contains("minimize_to_tray", ControlTools.OptionNames);

        r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["minimize_to_tray"] = true });
        Assert.True(Json(r).GetProperty("minimizeToTray").GetBoolean());

        _app.LastOptions = null;
        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["minimize_to_tray"] = "parfois" });
        Assert.True(bad.IsError); // not a boolean: refused before it reaches the app
        Assert.Null(_app.LastOptions);
    }

    [Fact]
    public async Task Get_state_reports_the_echo_gain_once_learned()
    {
        await using var client = await Connect();
        var before = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.False(before.TryGetProperty("echoGainDb", out _)); // unknown until the assistant has spoken for a while

        _app.State = _app.State with { EchoGainDb = -14.5 };
        var state = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
        Assert.Equal(-14.5, state.GetProperty("echoGainDb").GetDouble());
    }

    [Fact]
    public async Task Set_options_passes_auto_search_and_show_web_view_and_get_state_reports_them()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["auto_search"] = true, ["show_web_view"] = true });
        Assert.NotEqual(true, r.IsError);
        Assert.True(_app.LastOptions!.AutoSearch);
        Assert.True(_app.LastOptions.ShowWebView);
        Assert.Null(_app.LastOptions.BrowsePages);
        var state = Json(r);
        Assert.True(state.GetProperty("autoSearch").GetBoolean());
        Assert.True(state.GetProperty("showWebView").GetBoolean());
        Assert.False(state.GetProperty("webView").GetProperty("visible").GetBoolean());
        Assert.Contains("auto_search", ControlTools.OptionNames);
        Assert.Contains("show_web_view", ControlTools.OptionNames);

        _app.LastOptions = null;
        Assert.True((await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["auto_search"] = "peut-être" })).IsError);
        Assert.Null(_app.LastOptions);
    }

    [Fact]
    public async Task Set_options_passes_notebooks_and_get_state_reports_them()
    {
        await using var client = await Connect();
        _app.State = _app.State with { NotebooksAvailable = true, NotebookTitles = ["etape de gestion de projet", "Plan de rénovation"] };
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["notebooks"] = false });
        Assert.NotEqual(true, r.IsError);
        Assert.False(_app.LastOptions!.Notebooks);
        var state = Json(r);
        Assert.False(state.GetProperty("notebooks").GetBoolean());
        Assert.True(state.GetProperty("notebooksAvailable").GetBoolean());
        Assert.Equal(2, state.GetProperty("notebookTitles").GetArrayLength());
        Assert.Contains("notebooks", ControlTools.OptionNames);

        _app.LastOptions = null;
        Assert.True((await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["notebooks"] = "souvent" })).IsError);
        Assert.Null(_app.LastOptions);
    }

    [Fact]
    public async Task Open_notebook_by_id_or_title_and_refuses_an_unknown_one()
    {
        await using var client = await Connect();
        var byTitle = await client.CallToolAsync("open_notebook", new Dictionary<string, object?> { ["notebook"] = "Plan de rénovation" });
        Assert.NotEqual(true, byTitle.IsError);
        var opened = Json(byTitle);
        Assert.Equal("n1", opened.GetProperty("id").GetString());
        Assert.Equal("https://notebooklm.google.com/notebook/n1", opened.GetProperty("address").GetString());
        Assert.True(opened.GetProperty("chrome").GetBoolean());

        var byId = await client.CallToolAsync("open_notebook", new Dictionary<string, object?> { ["notebook"] = "ad76" });
        Assert.Equal("etape de gestion de projet", Json(byId).GetProperty("title").GetString());

        var unknown = await client.CallToolAsync("open_notebook", new Dictionary<string, object?> { ["notebook"] = "Cuisine" });
        Assert.True(unknown.IsError);
        Assert.Contains("Plan de rénovation", string.Concat(unknown.Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().Select(c => c.Text)));

        Assert.True((await client.CallToolAsync("open_notebook", new Dictionary<string, object?> { ["notebook"] = "  " })).IsError);
        Assert.Equal(["open-notebook:Plan de rénovation", "open-notebook:ad76", "open-notebook:Cuisine"], _app.Calls.Where(c => c.StartsWith("open-notebook:")));
    }

    [Fact]
    public async Task Hide_web_view_closes_the_panel_and_returns_the_state()
    {
        await using var client = await Connect();
        _app.State = _app.State with { WebView = new WebViewState(true, "Cinéma Opéra", "https://cine.ex/") };
        var r = await client.CallToolAsync("hide_web_view");
        Assert.NotEqual(true, r.IsError);
        Assert.Contains("hide-web-view", _app.Calls);
        Assert.False(Json(r).GetProperty("webView").GetProperty("visible").GetBoolean());
    }

    [Fact]
    public async Task Set_options_passes_voice_commands_and_get_state_reports_paused_and_asleep()
    {
        await using var client = await Connect();
        var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["voice_commands"] = true });
        Assert.NotEqual(true, r.IsError);
        Assert.True(_app.LastOptions!.VoiceCommands);
        var state = Json(r);
        Assert.True(state.GetProperty("voiceCommands").GetBoolean());
        foreach (var field in new[] { "commandModelAvailable", "paused", "asleep" })
            Assert.True(state.TryGetProperty(field, out _), field);
        Assert.Contains("voice_commands", ControlTools.OptionNames);
    }

    [Fact]
    public async Task Run_command_runs_by_name_and_rejects_an_unknown_one_with_the_list()
    {
        await using var client = await Connect();
        var paused = Json(await client.CallToolAsync("run_command", new Dictionary<string, object?> { ["name"] = "pause" }));
        Assert.True(paused.GetProperty("done").GetBoolean());
        Assert.Equal("Commande : pause", paused.GetProperty("notice").GetString());
        Assert.True(paused.GetProperty("state").GetProperty("paused").GetBoolean());
        var resumed = Json(await client.CallToolAsync("run_command", new Dictionary<string, object?> { ["name"] = "continue" }));
        Assert.False(resumed.GetProperty("state").GetProperty("paused").GetBoolean());
        var nothing = Json(await client.CallToolAsync("run_command", new Dictionary<string, object?> { ["name"] = "continue" }));
        Assert.False(nothing.GetProperty("done").GetBoolean());
        Assert.Equal("Rien en pause", nothing.GetProperty("notice").GetString());

        var bad = await client.CallToolAsync("run_command", new Dictionary<string, object?> { ["name"] = "dance" });
        Assert.True(bad.IsError);
        Assert.Contains("next_voice", Text(bad));
        Assert.DoesNotContain("command:dance", _app.Calls);
    }

    [Fact]
    public async Task List_commands_gives_phrases_and_thresholds()
    {
        await using var client = await Connect();
        var list = Json(await client.CallToolAsync("list_commands"));
        var first = list[0];
        Assert.Equal("pause", first.GetProperty("name").GetString());
        Assert.Equal(0.83, first.GetProperty("threshold").GetDouble());
        Assert.True(first.GetProperty("trained").GetBoolean());
        Assert.Equal("arrête", list[1].GetProperty("transcriptOnly")[0].GetString());
    }

    [Fact]
    public async Task Train_command_takes_two_recordings()
    {
        await using var client = await Connect();
        var wav = Convert.ToBase64String(new byte[] { 1, 2, 3 });
        var r = Json(await client.CallToolAsync("train_command", new Dictionary<string, object?> { ["name"] = "pause", ["wavs_base64"] = new[] { wav, wav } }));
        Assert.True(r.GetProperty("recognized").GetBoolean());
        Assert.Equal(0.83, r.GetProperty("threshold").GetDouble());
        Assert.Equal(2, _app.LastTraining!.Count);

        Assert.True((await client.CallToolAsync("train_command", new Dictionary<string, object?> { ["name"] = "pause", ["wavs_base64"] = new[] { wav } })).IsError);
        Assert.True((await client.CallToolAsync("train_command", new Dictionary<string, object?> { ["name"] = "dance", ["wavs_base64"] = new[] { wav, wav } })).IsError);
    }

    [Fact]
    public async Task Expand_web_view_fills_the_window_and_is_refused_with_no_page()
    {
        await using var client = await Connect();
        var none = await client.CallToolAsync("expand_web_view", new Dictionary<string, object?> { ["expanded"] = true });
        Assert.True(none.IsError);
        Assert.Contains("No page is shown", Text(none));

        _app.State = _app.State with { WebView = new WebViewState(true, "Cinéma Opéra", "https://cine.ex/") };
        var big = await client.CallToolAsync("expand_web_view", new Dictionary<string, object?> { ["expanded"] = true });
        Assert.True(Json(big).GetProperty("webView").GetProperty("expanded").GetBoolean());
        var back = await client.CallToolAsync("expand_web_view", new Dictionary<string, object?> { ["expanded"] = false });
        Assert.False(Json(back).GetProperty("webView").GetProperty("expanded").GetBoolean());
        Assert.Contains("expand-web-view:True", _app.Calls);
    }

    [Fact]
    public async Task Get_web_view_returns_the_picture_title_and_address_or_says_nothing_is_shown()
    {
        await using var client = await Connect();
        var none = await client.CallToolAsync("get_web_view");
        Assert.NotEqual(true, none.IsError);
        Assert.Empty(none.Content.OfType<ImageContentBlock>());
        Assert.Contains("No page is shown", Text(none));

        _app.WebViewShown = new WebViewImage([0xFF, 0xD8, 0xFF, 0xD9], "Cinéma Opéra — Jonquière", "https://cine.ex/");
        var shown = await client.CallToolAsync("get_web_view");
        var image = Assert.Single(shown.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/jpeg", image.MimeType);
        Assert.Equal([0xFF, 0xD8, 0xFF, 0xD9], image.DecodedData.ToArray());
        var text = Assert.Single(shown.Content.OfType<TextContentBlock>()).Text;
        Assert.Contains("Cinéma Opéra — Jonquière", text);
        Assert.Contains("https://cine.ex/", text);
    }

    [Fact]
    public async Task A_waited_answer_lists_the_pages_read()
    {
        await using var client = await Connect();
        var waiting = client.CallToolAsync("ask_text", new Dictionary<string, object?> { ["question"] = "Quels films ?", ["wait"] = true }).AsTask();
        _app.Answer.SetResult(new QuestionResult
        {
            Id = "q1", Status = "completed", Answer = "Dune à 19 h 15.",
            Pages = [new Core.Browsing.PageVisit("Cinéma Opéra", "https://cine.ex/"), new Core.Browsing.PageVisit("Horaires", "https://cine.ex/horaires")],
        });
        var pages = Json(await waiting.WaitAsync(TimeSpan.FromSeconds(10))).GetProperty("pages");
        Assert.Equal(2, pages.GetArrayLength());
        Assert.Equal("Horaires", pages[1].GetProperty("title").GetString());
        Assert.Equal("https://cine.ex/horaires", pages[1].GetProperty("url").GetString());
    }

    [Fact]
    public async Task A_waited_answer_lists_its_memories_and_which_are_cited()
    {
        await using var client = await Connect();
        var waiting = client.CallToolAsync("ask_text", new Dictionary<string, object?> { ["question"] = "Où j'habite ?", ["wait"] = true }).AsTask();
        _app.Answer.SetResult(new QuestionResult
        {
            Id = "q1", Status = "completed", Answer = "Au Saguenay [M1].",
            Memories = [new CitedMemory("M1", "Habite au Saguenay", true), new CitedMemory("M2", "Aime le café", false)],
        });
        var memories = Json(await waiting.WaitAsync(TimeSpan.FromSeconds(10))).GetProperty("memories");
        Assert.Equal(2, memories.GetArrayLength());
        Assert.Equal("M1", memories[0].GetProperty("tag").GetString());
        Assert.Equal("Habite au Saguenay", memories[0].GetProperty("text").GetString());
        Assert.True(memories[0].GetProperty("cited").GetBoolean());
        Assert.False(memories[1].GetProperty("cited").GetBoolean());
    }

    [Fact]
    public async Task Refresh_voices_reaches_the_app()
    {
        await using var client = await Connect();
        Assert.NotEqual(true, (await client.CallToolAsync("refresh_voices")).IsError);
        Assert.Equal(["voices"], _app.Calls);
    }


    [Fact]
    public async Task Run_checks_gives_the_view_s_wording_and_the_summary()
    {
        await using var client = await Connect();
        var page = Json(await client.CallToolAsync("run_checks"));
        Assert.Equal(["run-checks"], _app.Calls);
        Assert.Equal(1, page.GetProperty("failedCount").GetInt32());
        Assert.Contains("peut transcrire et répondre", page.GetProperty("summary").GetString());
        var failed = page.GetProperty("steps").EnumerateArray().First(s => s.GetProperty("failed").GetBoolean());
        Assert.Equal("Reconnaissance des voix (fichier)", failed.GetProperty("label").GetString());
        Assert.Contains("modèle introuvable", failed.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Run_checks_joins_a_run_already_going()
    {
        _app.ChecksRunInProgress = true;
        try
        {
            await using var client = await Connect();
            var page = Json(await client.CallToolAsync("run_checks"));
            Assert.True(page.GetProperty("running").GetBoolean());
            Assert.Equal("en cours", page.GetProperty("summary").GetString());
        }
        finally { _app.ChecksRunInProgress = false; }
    }

    [Fact]
    public async Task Get_log_gives_the_tail_newest_first_and_only_errors_on_request()
    {
        await using var client = await Connect();
        var all = Json(await client.CallToolAsync("get_log"));
        Assert.Contains("app.log", all.GetProperty("path").GetString());
        Assert.Equal(3, all.GetProperty("lines").GetArrayLength());

        var errors = Json(await client.CallToolAsync("get_log", new Dictionary<string, object?> { ["only_errors"] = true }));
        Assert.Equal(2, errors.GetProperty("lines").GetArrayLength());
        Assert.All(errors.GetProperty("lines").EnumerateArray(), l => Assert.True(l.GetProperty("failed").GetBoolean()));

        // The line carrying a key shows no value: the app redacts before it reaches the agent.
        var withKey = errors.GetProperty("lines").EnumerateArray().First(l => l.GetProperty("text").GetString()!.Contains("API_KEY"));
        Assert.Contains("LITELLM_API_KEY=…", withKey.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Run_checks_answers_with_the_window_s_labels_and_no_key_value()
    {
        await using var client = await Connect();
        var page = Json(await client.CallToolAsync("run_checks"));
        // The id and the status are the window's; a skipped line explains itself with its setting, not a value.
        var steps = page.GetProperty("steps");
        Assert.Equal(2, steps.GetArrayLength());
        Assert.Equal("whisper", steps[0].GetProperty("id").GetString());
        Assert.Equal("ok", steps[0].GetProperty("status").GetString());
        var failed = steps[1];
        Assert.Equal("speaker-model file", failed.GetProperty("id").GetString());
        Assert.Equal("échoué", failed.GetProperty("status").GetString());
        Assert.DoesNotContain("sk-", failed.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Get_log_clamps_the_number_of_lines()
    {
        await using var client = await Connect();
        await client.CallToolAsync("get_log", new Dictionary<string, object?> { ["lines"] = 9000 });
        Assert.Contains("get-log:2000:False", _app.Calls);
    }

    [Fact]
    public async Task Get_state_reports_the_last_run_and_what_failed()
    {
        await using var client = await Connect();
        await client.CallToolAsync("run_checks");
        var state = Json(await client.CallToolAsync("get_state"));
        Assert.Equal(1, state.GetProperty("checksFailed").GetInt32());
        Assert.Equal("Reconnaissance des voix (fichier)", state.GetProperty("checksFailedNames")[0].GetString());
    }

    [Fact]
    public async Task Side_view_about_opens_A_propos_in_Outils_and_get_state_reports_the_Nouveautes_banner()
    {
        await using var client = await Connect();
        var state = Json(await client.CallToolAsync("get_state"));
        Assert.False(state.TryGetProperty("whatsNew", out var none) && none.ValueKind != System.Text.Json.JsonValueKind.Null); // none: left out

        await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["side_view"] = "voices" });
        state = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["side_view"] = " About " }));
        Assert.Equal("about", _app.LastOptions!.SideView);
        Assert.Equal("about", state.GetProperty("toolsView").GetString());
        Assert.True(state.GetProperty("toolsWindowOpen").GetBoolean());
        Assert.Equal("voices", state.GetProperty("mainSideView").GetString()); // the main side bar is unchanged

        _app.State = _app.State with { WhatsNew = new ControlWhatsNew("0.2.0", ["Thème clair.", "Fenêtre Réglages."]) };
        state = Json(await client.CallToolAsync("get_state"));
        Assert.Equal("0.2.0", state.GetProperty("whatsNew").GetProperty("version").GetString());
        Assert.Equal(["Thème clair.", "Fenêtre Réglages."], state.GetProperty("whatsNew").GetProperty("lines").EnumerateArray().Select(l => l.GetString()));
    }

    [Fact]
    public async Task Set_options_opens_the_new_side_bar_views()
    {
        await using var client = await Connect();
        foreach (var view in new[] { "diagnostics", "journal", "assistant", " Assistant " })
        {
            var r = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["side_view"] = view });
            Assert.NotEqual(true, r.IsError);
        }
        var bad = await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["side_view"] = "checks" });
        Assert.Equal(true, bad.IsError);
        Assert.Contains("diagnostics", Text(bad));
        Assert.Contains("assistant", Text(bad));
    }

    [Fact]
    public async Task Get_events_waits_for_new_events()
    {
        await using var client = await Connect();
        _events.Append("question", new { text = "Q" });
        var page = Json(await client.CallToolAsync("get_events", new Dictionary<string, object?> { ["after_seq"] = 0 }));
        Assert.Equal("question", page.GetProperty("events")[0].GetProperty("type").GetString());
        var last = page.GetProperty("lastSeq").GetInt64();

        var waiting = client.CallToolAsync("get_events", new Dictionary<string, object?> { ["after_seq"] = last, ["wait_ms"] = 10_000 }).AsTask();
        await Task.Delay(100);
        _events.Append("answer_text", new { text = "Bon" });
        var next = Json(await waiting.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal("answer_text", next.GetProperty("events")[0].GetProperty("type").GetString());
    }
}
