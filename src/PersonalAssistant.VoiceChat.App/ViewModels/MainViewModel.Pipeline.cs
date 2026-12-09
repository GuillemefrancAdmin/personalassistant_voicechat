using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.App.Controls;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Browsing;
using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Face3D;
using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Notebooks;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Stt;
using PersonalAssistant.VoiceChat.Core.Text;
using PersonalAssistant.VoiceChat.Core.Tts;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>Transcription and answer: the frames of a turn become a request for <see cref="AnswerPipeline"/>, the answer streams into the window as it is produced, and the audio it synthesised is recorded so « Réplay » can play it back.</summary>
public partial class MainViewModel
{
    // ---- Transcription / answer ---------------------------------------------------------

    private static AnswerRequest Convert(List<float[]> frames, int sampleRate, PipelineMode mode, bool expressive = false, bool relay = false)
    {
        var t0 = Stopwatch.GetTimestamp();
        var samples = Resampler.To16kMono(frames, sampleRate);
        var wav = WavEncoder.Encode16BitMono(samples, Resampler.ModelSampleRate);
        var convertMs = Math.Round(Stopwatch.GetElapsedTime(t0).TotalMilliseconds, 1);
        return new AnswerRequest(wav, mode, expressive, relay, WavEncoder.DurationMs(wav), convertMs);
    }

    private static string Describe(IReadOnlyCollection<float[]> frames, int sampleRate)
    {
        var all = frames.SelectMany(f => f).ToArray();
        if (all.Length == 0) return "0 ms";
        var peak = all.Max(Math.Abs);
        return $"{all.Length * 1000.0 / sampleRate:0} ms, rms={VoiceActivityDetector.LevelDb(all):0.0} dBFS, peak={peak:0.000}";
    }

    private MessageStatsViewModel StatsFor(string id)
    {
        if (!_statsById.TryGetValue(id, out var stats))
        {
            stats = new MessageStatsViewModel(VoiceName);
            _statsById[id] = stats;
        }
        return stats;
    }

    /// <summary>Sends a recording and shows (and reads aloud) the result.</summary>
    private Task ProcessAudioAsync(List<float[]> frames, int sampleRate, long stopTimestamp, ControlQuestion? control = null,
        Task<CompletionResult>? transcript = null) =>
        ProcessAsync(frames, sampleRate, null, stopTimestamp, control, transcript);

    /// <summary>Answers a question given as text (local control point), exactly as a transcribed one.</summary>
    internal Task ProcessTextAsync(string question, ControlQuestion control) =>
        ProcessAsync(null, 0, question, _time.GetTimestamp(), control);

    /// <summary>Something an agent following the app can see (local control point): a type and its data.</summary>
    public event Action<string, object?>? Activity;

    private void Report(string type, object? data = null) => Activity?.Invoke(type, data);

    /// <summary>From recorded frames, or from <paramref name="textQuestion"/> (no transcription); then
    /// streams, reads aloud and records the result. <paramref name="control"/> learns how it ended.</summary>
    private async Task ProcessAsync(List<float[]>? frames, int sampleRate, string? textQuestion, long stopTimestamp, ControlQuestion? control,
        Task<CompletionResult>? transcript = null)
    {
        // While the onboarding is open the next question is the person's reply to it (an ordinary question goes on).
        if (_onboarding.IsOpen && Mode == PipelineMode.Answer)
        {
            var (takenByOnboarding, startedForOnboarding) = await HandleOnboardingInputAsync(frames, sampleRate, textQuestion, control, transcript);
            if (takenByOnboarding) return;
            transcript = startedForOnboarding;
        }
        // While a voice registration is open the next question is the person's reply to it (an ordinary question goes on).
        if (_registration.IsOpen && Mode == PipelineMode.Answer)
        {
            var (taken, started) = await HandleRegistrationInputAsync(frames, sampleRate, textQuestion, control, transcript);
            if (taken) return;
            transcript = started;
        }
        // A newer question while the last answer is still being read aloud (or paused): the conversation keeps what was
        // heard of it. Before this question takes its history; once only (a barge-in already did it before stopping).
        if (_speech.IsSpeaking || AnswerPaused || _pausedByBargeIn)
            KeepInterruptedTurn(AnswerPaused || _pausedByBargeIn ? _pausedAtTs : _time.GetTimestamp());
        _replay.Stop(); // replay never plays over an answer
        NoteHeard(byUser: true); // a question: the relances wait
        var pendingNudge = TakePendingNudge();
        var recentAnswer = RecentAnswer();
        IsProcessing = true;
        ClearError(); // a new question: the last error card goes
        SetStreamingText("");
        StreamingQuestion = "";
        StreamingSearches = SearchLines.Empty;
        WebView.Reset(); // the previous answer's page goes away
        if (AnswerPaused || _pausedByBargeIn) StopVoice(); // a new question drops the paused answer
        var mode = Mode;
        // A proposed search is answered by the next recording only.
        var pending = _pendingSearch;
        _pendingSearch = null;
        // A question about the notebooks waiting for « which notebook » is answered by the next question only.
        var pendingNotebook = _pendingNotebook;
        _pendingNotebook = null;
        // Reading the list refreshes it in the background when it is stale: notebooks that were unavailable (the proxy's
        // NotebookLM login expired) come back without a restart.
        _ = _notebookCatalog?.Current;
        var notebookStarted = false; // a notebook was asked and has not answered yet
        var searches = SearchLines.Empty;
        var speak = mode == PipelineMode.Answer && SpeakAnswers;
        var msg = new SpeechMessage($"{DateTime.UtcNow.Ticks:x}-{Random.Shared.Next(0x10000):x4}", stopTimestamp);
        _currentMessageId = msg.Id;
        _answerCts?.Cancel(); // a newer question replaces the old one
        var cts = new CancellationTokenSource();
        _answerCts = cts;
        var stopToRequestMs = _time.GetElapsedTime(stopTimestamp).TotalMilliseconds;
        var stats = StatsFor(msg.Id);
        stats.Update(s => s with { StopToRequestMs = stopToRequestMs });
        if (speak) _speech.BeginMessage(msg);
        var chunker = new SpeechChunker(() => TtsChunkingId);
        var question = "";
        var full = "";
        string? answerFrom = null;
        SpeakerResult? speaker = null;
        // The conversation this question is asked in: its turns go with the request (Conversation option),
        // and the answer is added to it even if another conversation is current by then.
        var ask = _library.BeginQuestion(mode == PipelineMode.Answer && ConversationEnabled);
        var history = ask.History;
        var answerState = new AnswerState(msg.Id, ask, mode == PipelineMode.Answer && ConversationEnabled);
        _answer = answerState;
        byte[]? questionWav = null;
        AnswerStats? serverStats = null;
        IReadOnlyList<UsedMemory> memories = []; // the long-term memories the proxy gave the model
        string Shown() => mode == PipelineMode.Answer ? SoundTags.StripForDisplay(full) : full;
        string Finish(string status, string? error = null)
        {
            control?.Done.TrySetResult(new QuestionResult
            {
                Id = control.Id, Status = status, Question = question.Length > 0 ? question : null,
                Answer = full.Length > 0 ? Shown() : null,
                Searches = searches.Searches, ProposedSearch = searches.HasProposed ? searches.Proposed : null,
                Error = error, Stats = serverStats, Memories = MemoryTags.Mark(memories, Shown()), Pages = searches.PagesRead,
                Notebook = searches.NotebookLines.FirstOrDefault(l => l.Kind == NotebookLine.Asked)?.Title,
                Notebooks = searches.NotebookLines,
            });
            return status;
        }
        try
        {
            var relay = mode == PipelineMode.Answer && Relay;
            var request = textQuestion is not null
                ? new AnswerRequest([], mode, speak && Expressive, relay, QuestionText: textQuestion)
                : await Task.Run(() => Convert(frames!, sampleRate, mode, speak && Expressive, relay), cts.Token);
            request = request with
            {
                WebSearch = relay && WebSearch, Pending = pending, History = history,
                RecognizeSpeakers = mode == PipelineMode.Answer && RecognizeSpeakers && textQuestion is null,
                PreviousSpeakerId = _previousSpeakerId,
                SpokenWelcome = speak,
                WelcomedSpeakerId = _welcomedSpeakerId,
                // A relance just said is the assistant's previous turn; else the last answer is the memory context.
                Preceding = mode == PipelineMode.Answer ? pendingNudge : null,
                LastAnswer = mode == PipelineMode.Answer ? recentAnswer : null,
                CiteMemory = mode == PipelineMode.Answer && CiteMemory,
                BrowsePages = relay && WebSearch && BrowsePages && BrowserAvailable,
                AutoSearch = AutoSearch,
                Notebooks = relay && Notebooks && NotebooksAvailable,
                PendingNotebook = pendingNotebook,
                WebView = ShowWebView,
                Emotion = EmotionFor(ask.ConversationId, speak),
                Whisper = UseWhisper,
                Transcript = transcript,
                // A recognised person other than the active profile answers with their own settings.
                SettingsFor = who => ProfileSettingsFor(who) is { } s
                    ? s with { Expressive = speak && s.Expressive, VoiceEmotion = speak && s.VoiceEmotion, BrowsePages = s.BrowsePages && BrowserAvailable }
                    : null,
                // Who the assistant is for the speaker, and what is known of them (the active profile's when not recognised).
                Person = ActivePersona(),
                PersonaFor = PersonaOf,
            };
            if (textQuestion is null)
            {
                AppLog.SaveRecording(request.Wav);
                questionWav = request.Wav;
            }
            else AppLog.Write($"control question: \"{textQuestion}\"");
            AppLog.Write($"send {mode}: audio={request.AudioMs} ms, convert={request.ConvertMs} ms, wav={request.Wav.Length} bytes, expressive={request.Expressive}, relay={request.Relay}, webSearch={request.WebSearch}, pending={(pending is null ? "-" : pending.Query)}, recognize={request.RecognizeSpeakers}");
            var tStart = _time.GetTimestamp();
            double? clientFirstTokenMs = null;
            VoiceCommand? spokenCommand = null; // the transcript is exactly a command: no answer
            string? taskLine = null; // the question was about a task by voice: this is said instead of an answer
            ProjectFlowResult? projectFlow = null;
            await foreach (var e in _pipeline.RunAsync(request, cts.Token))
            {
                switch (e)
                {
                    case QuestionReady q when textQuestion is null && mode == PipelineMode.Answer && IsTranscriptCommand(q.Text, out var said):
                        spokenCommand = said;
                        question = q.Text;
                        break;
                    case QuestionReady q:
                        question = q.Text;
                        answerState.Question = q.Text;
                        if (mode == PipelineMode.Answer && !request.RecognizeSpeakers) TellUnreadTasks(ActiveProfileId, msg.Id, speak ? msg : null);
                        if (mode == PipelineMode.Answer && full.Length == 0 && await HandleTaskRequestAsync(q.Text, speaker?.Id ?? ActiveProfileId, cts.Token) is { } line)
                            taskLine = line;
                        if (taskLine is null && mode == PipelineMode.Answer && full.Length == 0 && pending is null && pendingNotebook is null)
                            projectFlow = HandleProjectQuestion(q.Text, ask.ConversationId);
                        StreamingQuestion = q.Text;
                        Report("question", new { id = msg.Id, control_id = control?.Id, text = q.Text });
                        break;
                    case SpeakerIdentified who:
                        speaker = who.Result;
                        if (who.Result.Id is { } speakerId && mode == PipelineMode.Answer)
                        {
                            ApplyProfile(speakerId, "voice");
                            if (speakerId != request.WelcomedSpeakerId) WelcomeSpeaker(speakerId, who.Result.Name ?? "", speak ? msg : null);
                        }
                        // The results of tasks that ran while this person was away come before the answer.
                        if (mode == PipelineMode.Answer) TellUnreadTasks(who.Result.Id, msg.Id, speak ? msg : null);
                        Report("speaker", new { id = msg.Id, name = who.Result.Known ? who.Result.Name : null, score = who.Result.Score, skipped = who.Result.Skipped, error = who.Result.Error });
                        AppLog.Write($"speaker: {(who.Result.Known ? who.Result.Name : "unknown")} score={who.Result.Score} skipped={who.Result.Skipped} error={who.Result.Error} in {who.Result.Ms} ms");
                        if (mode == PipelineMode.Answer) RefineSpeakerInBackground(who.Result);
                        break;
                    case SearchStarted started:
                        searches = searches with { Searches = [.. searches.Searches, started.Query] };
                        StreamingSearches = searches;
                        Report("search_started", new { id = msg.Id, query = started.Query });
                        break;
                    case SearchProposed proposed:
                        _pendingSearch = proposed.Pending;
                        searches = searches with { Proposed = proposed.Pending.Query };
                        StreamingSearches = searches;
                        AppLog.Write($"search proposed: {proposed.Pending.Query}");
                        Report("search_proposed", new { id = msg.Id, query = proposed.Pending.Query });
                        break;
                    case NotebookStarted nb:
                        notebookStarted = true;
                        searches = searches with { Notebooks = [.. searches.NotebookLines, new NotebookLine(NotebookLine.Asked, nb.Notebook, nb.NotebookId, NotebookLinks.Address(nb.NotebookId, null))] };
                        StreamingSearches = searches;
                        AppLog.Write($"notebook asked: \"{nb.Notebook}\" question=\"{nb.Question}\"");
                        Report("notebook_started", new { id = msg.Id, notebook = nb.Notebook, notebook_id = nb.NotebookId, question = nb.Question });
                        break;
                    case NotebookWaiting:
                        Report("notebook_wait", new { id = msg.Id });
                        break;
                    case NotebookSourcesCited cited:
                        notebookStarted = false;
                        searches = searches with
                        {
                            Notebooks = [.. searches.NotebookLines, .. cited.Sources.Select(src => new NotebookLine(NotebookLine.Source, src.Title, null, src.Url))],
                        };
                        StreamingSearches = searches;
                        AppLog.Write($"notebook sources: {cited.Sources.Count}");
                        break;
                    case NotebookAskedWhich which:
                        _pendingNotebook = which.Pending;
                        Report("notebook_asked_which", new { id = msg.Id, notebooks = which.Titles });
                        break;
                    case NotebookNotFound notFound:
                        notebookStarted = false;
                        _pendingNotebook = notFound.Pending;
                        AppLog.Write($"notebook not found; notebooks: {string.Join(", ", notFound.Titles)}");
                        Report("notebook_not_found", new { id = msg.Id, notebooks = notFound.Titles });
                        break;
                    case NotebookCreated created:
                        searches = searches with { Notebooks = [.. searches.NotebookLines, new NotebookLine(NotebookLine.Created, created.Title, created.Id, created.Address)] };
                        StreamingSearches = searches;
                        AppLog.Write($"notebook created: \"{created.Title}\" ({created.Id})");
                        Report("notebook_created", new { id = msg.Id, notebook_id = created.Id, title = created.Title, url = created.Address });
                        break;
                    case NotebookFailed failed:
                        notebookStarted = false;
                        AppLog.Write($"notebook failed: {failed.Reason}");
                        Report("notebook_failed", new { id = msg.Id, reason = failed.Reason });
                        break;
                    case PageLoading loading:
                        WebView.Started(loading.Url);
                        break;
                    case PageFrameReady frame:
                        WebView.Frame(frame.Url, frame.Jpeg);
                        break;
                    case PageVisited visited:
                        WebView.Opened(visited.Title, visited.Url, visited.Requested);
                        searches = searches with { Pages = [.. searches.PagesRead, new PageVisit(visited.Title, visited.Url.ToString())] };
                        StreamingSearches = searches;
                        AppLog.Write($"page read: {visited.Url} \"{visited.Title}\"");
                        Report("page_opened", new { id = msg.Id, title = visited.Title, url = visited.Url.ToString() });
                        break;
                    case PageSkipped skipped:
                        WebView.Failed(skipped.Url, skipped.Reason);
                        AppLog.Write($"page skipped: {skipped.Url} ({skipped.Reason})");
                        Report("page_failed", new { id = msg.Id, url = skipped.Url.ToString(), reason = skipped.Reason });
                        break;
                    case MemoriesUsed used:
                        memories = MemoryHeaders.Merge(memories, used.Memories);
                        AppLog.Write($"memories: {used.Memories.Count} ({string.Join(", ", used.Memories.Select(m => m.Tag))})");
                        Report("memories", new { id = msg.Id, memories = used.Memories.Select(m => new { tag = m.Tag, text = m.Text }) });
                        break;
                    case EmotionChosen chosen:
                        ApplyEmotion(ask.ConversationId, msg, chosen.Emotion, speak);
                        break;
                    case TextDelta d:
                        clientFirstTokenMs ??= _time.GetElapsedTime(tStart).TotalMilliseconds;
                        full += d.Text;
                        answerState.Full = full;
                        Report("answer_text", new { id = msg.Id, text = d.Text });
                        SetStreamingText(mode == PipelineMode.Answer ? SoundTags.StripForDisplay(full) : full);
                        if (speak) foreach (var chunk in chunker.Feed(full, false)) _speech.Enqueue(chunk, msg);
                        break;
                    case Completed c:
                        answerFrom = c.Stats.AnswerFrom;
                        serverStats = c.Stats;
                        AppLog.Write($"done: question=\"{question}\" text=\"{(full.Length > 200 ? full[..200] + "…" : full)}\" first={c.Stats.FirstTokenMs} gen={c.Stats.GenerateMs} tokens={c.Stats.PromptTokens}->{c.Stats.CompletionTokens} from={c.Stats.AnswerFrom}{(c.Stats.ForeignDropped is { } foreign ? $" foreign-dropped=\"{foreign}\"" : "")}");
                        var total = _time.GetElapsedTime(tStart).TotalMilliseconds;
                        stats.Update(s => s with { Server = c.Stats, ClientFirstTokenMs = clientFirstTokenMs, ClientTotalMs = total });
                        break;
                }
                if (spokenCommand is not null || taskLine is not null || projectFlow is not null) break;
            }
            if (projectFlow is not null)
            {
                await cts.CancelAsync();
                _recorder.Discard(msg.Id);
                full = projectFlow.Message;
                SetStreamingText("");
                StreamingQuestion = "";
                StreamingSearches = SearchLines.Empty;
                LiveText = "";
                IsProcessing = false;
                ShowNotice(full, sticky: false);
                SpeakLine(full);
                var projectStatus = Finish("command");
                Report("completed", new { id = msg.Id, control_id = control?.Id, status = projectStatus, question, notice = full });
                return;
            }
            if (taskLine is not null)
            {
                await cts.CancelAsync(); // the sentence below replaces the answer
                full = taskLine;
                answerState.Full = full;
                Report("answer_text", new { id = msg.Id, text = taskLine });
                SetStreamingText(full);
            }
            if (spokenCommand is not null)
            {
                await cts.CancelAsync(); // the answer is not made
                _pendingSearch ??= pending; // a proposed search was not answered by this
                _pendingNotebook ??= pendingNotebook;
                _recorder.Discard(msg.Id);
                SetStreamingText("");
                StreamingQuestion = "";
                StreamingSearches = SearchLines.Empty;
                LiveText = "";
                var notice = RunCommand(spokenCommand, "transcript", question);
                Finish("command");
                Report("completed", new { id = msg.Id, control_id = control?.Id, status = "command", question, notice });
                return;
            }
            if (full.Length > 0 && speak)
                foreach (var chunk in chunker.Feed(full, true)) _speech.Enqueue(chunk, msg);
            // The notebooks' login expired: said once, after the answer, so the user knows how to get them back.
            if (mode == PipelineMode.Answer && full.Length > 0 && TakeSignInLine(question))
            {
                AppLog.Write("notebooks: sign-in line said");
                if (speak) _speech.Enqueue(NotebookAuth.SpokenLine, msg);
            }
            if (full.Length == 0)
            {
                AppLog.Write("empty transcript: nothing to show");
                ShowProblem(string.Format(Strings.Pipeline_NothingReturned, TranscriberId == Transcribers.Whisper ? "Whisper" : "Gemma"),
                    kind: FriendlyError.TranscriptionFailed);
            }
            if (full.Length > 0)
            {
                var shown = Shown();
                if (mode == PipelineMode.Answer && shown.Length > 0) RememberAnswer(shown);
                // Conversation mode: the turn is kept unless the option was turned off meanwhile, or the
                // answer was made from the audio because the question could not be transcribed.
                ConversationTurn? turn = mode == PipelineMode.Answer && question.Length > 0 && answerFrom == "text"
                    ? new ConversationTurn(question, MemoryTags.Strip(shown)) : null; // memory tags never go back to the model
                if (answerState.Interrupted) turn = null; // a newer question already kept what was heard of it
                // Who spoke last (greeting only when it changes); not updated if another conversation
                // became current while this answer was being made.
                if (mode == PipelineMode.Answer && ask.Generation == _conversation.Generation)
                    _previousSpeakerId = SpeakerTracking.Next(_previousSpeakerId, speaker);
                if (mode == PipelineMode.Answer && !answerState.Interrupted && ShouldOfferRegistration(speaker, request.AudioMs, textQuestion is null && question.Trim().Length > 0))
                    _ = OfferRegistrationWhenQuietAsync(msg.Id, speaker, questionWav);
                else if (mode == PipelineMode.Answer && !answerState.Interrupted && ShouldOfferOnboarding(speaker))
                    _ = OfferOnboardingWhenQuietAsync(speaker!.Id!, speaker.Name ?? "", msg.Id);
                var entry = mode == PipelineMode.Answer
                    ? new SavedEntry
                    {
                        Kind = SavedEntry.ExchangeKind, Question = question, Answer = shown, SearchProposed = searches.Proposed,
                        Searches = searches.Searches, Speaker = speaker is { Known: true } ? speaker.Name : null,
                        FromControl = control is not null, Stats = stats.Stats, Memories = memories, Pages = searches.PagesRead,
                        Notebooks = searches.NotebookLines,
                    }
                    : new SavedEntry { Kind = SavedEntry.TranscriptKind, Text = full, FromControl = control is not null, Stats = stats.Stats };
                var saved = _library.AddEntry(ask, entry, turn, ConversationEnabled, questionWav);
                if (saved is not null)
                {
                    SaveProjectDocument(ask.ConversationId);
                    answerState.TurnNumber = saved.Turn;
                    if (_library.IsCurrent(ask.ConversationId))
                    {
                        Exchanges.Insert(0, new ExchangeViewModel(saved.Number, saved.Text, saved.Question, saved.Answer, stats, searches,
                            saved.Turn, saved.Speaker, saved.FromControl, ask.ConversationId, saved.QuestionAudio, null, ToggleReplay,
                            saved.Memories));
                        OnPropertyChanged(nameof(ExchangeCount));
                        OnPropertyChanged(nameof(HasReplayableAudio));
                    }
                    // The answer's voice is saved with it once it has finished playing.
                    if (speak && (_recorder.Has(msg.Id) || _speech.IsSpeaking))
                        _pendingAnswerAudio[msg.Id] = (ask.ConversationId, saved.Number);
                    else _recorder.Discard(msg.Id);
                    FinishAnswerAudio();
                }
                else _recorder.Discard(msg.Id);
            }
            else _recorder.Discard(msg.Id);
            SetStreamingText("");
            StreamingQuestion = "";
            StreamingSearches = SearchLines.Empty;
            LiveText = "";
            var status = Finish(full.Length > 0 ? "completed" : "empty");
            Report("completed", new
            {
                id = msg.Id, control_id = control?.Id, status, question, stats = serverStats,
                memories = MemoryTags.Mark(memories, Shown()).Select(m => new { tag = m.Tag, text = m.Text, cited = m.Cited }),
            });
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer question, or stopped.
            AppLog.Write("answer cancelled");
            if (notebookStarted) Report("notebook_failed", new { id = msg.Id, reason = "stopped" });
            _recorder.Discard(msg.Id);
            var status = Finish(_currentMessageId is { } current && current != msg.Id ? "replaced" : "stopped");
            Report("failed", new { id = msg.Id, control_id = control?.Id, status });
        }
        catch (ModelException e)
        {
            AppLog.Write($"model error: {e.Message}");
            Finish("failed", e.Message);
            Report("failed", new { id = msg.Id, control_id = control?.Id, status = "failed", error = e.Message });
            ShowError(e, RetryQuestion(frames, sampleRate, textQuestion ?? (question.Length > 0 ? question : null)));
            SetStreamingText("");
            StreamingQuestion = "";
            StreamingSearches = SearchLines.Empty;
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            Finish("failed", $"LiteLLM unreachable: {e.Message}");
            Report("failed", new { id = msg.Id, control_id = control?.Id, status = "failed", error = e.Message });
            ShowError(e is HttpRequestException ? new ModelException($"LiteLLM unreachable: {e.Message}", e, failure: ModelFailure.Unreachable) : e,
                RetryQuestion(frames, sampleRate, textQuestion ?? (question.Length > 0 ? question : null)));
            SetStreamingText("");
            StreamingQuestion = "";
            StreamingSearches = SearchLines.Empty;
        }
        finally
        {
            _library.EndQuestion(ask);
            if (_currentMessageId == msg.Id) IsProcessing = false;
            NoteHeard(byUser: false); // the answer is over: the silence count starts now
        }
    }

    private void SetStreamingText(string text)
    {
        _pendingStreamingText = text;
        if (text.Length == 0)
        {
            StreamingText = "";
            return;
        }
        if (_streamingUpdateQueued) return;
        _streamingUpdateQueued = true;
        _dispatcher.InvokeAsync(() =>
        {
            _streamingUpdateQueued = false;
            if (IsProcessing) StreamingText = _pendingStreamingText;
        }, DispatcherPriority.Render);
    }

}
