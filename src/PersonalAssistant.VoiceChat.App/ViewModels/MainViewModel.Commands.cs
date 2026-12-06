using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.History;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Text;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>A line of the command list (help notice and Réglages).</summary>
public sealed record CommandLine(string Label, string Phrases)
{
    /// <summary>What a screen reader says for the line: « pause : « pause », « attends » ».</summary>
    public override string ToString() => $"{Label} : {Phrases}";
}

/// <summary>« Commandes vocales »: short spoken commands recognized on the PC (Vosk, restricted to the command phrases)
/// and run at once, without Gemma; pausing and resuming the spoken answer; sleep; training on the user's voice.</summary>
public sealed partial class MainViewModel
{
    private VoskCommandRecognizer _commandRecognizer = null!;
    private CommandTraining _commandTraining = new();
    private string _commandTrainingPath = "";
    private DispatcherTimer? _noticeTimer;
    // Read on the capture thread: a paused answer is silent, so the voice detection uses its normal threshold.
    private volatile bool _answerPausedForVad;
    // The answer went quiet because the user started speaking over it; what they said decides what happens to it.
    private bool _pausedByBargeIn;

    private void InitVoiceCommands(string appDirectory, bool enabled)
    {
        _commandRecognizer = new VoskCommandRecognizer(SpeakerRecognition.ResolvePath(Settings.CommandModel, appDirectory));
        _commandTrainingPath = CommandTraining.DefaultPath(_preferencesPath);
        _commandTraining = CommandTraining.Load(_commandTrainingPath);
        VoiceCommandsEnabled = enabled;
        _ = Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var reason = _commandRecognizer.Warm();
            AppLog.Write(reason is null
                ? $"commands: model ready in {sw.ElapsedMilliseconds} ms ({_commandTraining.Thresholds.Count} trained)"
                : $"commands: model unavailable ({reason}); transcript fallback only");
            Post(() =>
            {
                CommandModelAvailable = reason is null;
                CommandModelStatus = reason ?? "";
            });
        });
    }

    /// <summary>« Commandes vocales » (remembered).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VoiceCommandsTooltip))]
    public partial bool VoiceCommandsEnabled { get; set; } = true;

    partial void OnVoiceCommandsEnabledChanged(bool value) => QueueSave();

    [ObservableProperty, NotifyPropertyChangedFor(nameof(VoiceCommandsTooltip))]
    public partial bool CommandModelAvailable { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(VoiceCommandsTooltip))]
    public partial string CommandModelStatus { get; set; } = Strings.Commands_ChargementDuModeleDeCommandes;

    public string VoiceCommandsTooltip => CommandModelAvailable
        ? Strings.Commands_DisUneCommandeCourteSeule
        : string.Format(Strings.Commands_CommandesReconnuesSeulementParLa, CommandModelStatus);

    /// <summary>The spoken answer is paused by the user (⏸, « pause »).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PauseButtonLabel), nameof(PauseButtonTooltip), nameof(ShowPauseButton))]
    public partial bool AnswerPaused { get; set; }

    partial void OnAnswerPausedChanged(bool value) => _answerPausedForVad = value;

    public bool ShowPauseButton => IsSpeaking || AnswerPaused;
    public string PauseButtonLabel => AnswerPaused ? Strings.Commands_Reprendre : Strings.Commands_Pause;
    public string PauseButtonTooltip => AnswerPaused ? Strings.Commands_ReprendreLaReponseLaOu : Strings.Commands_MettreLaReponseEnPause;

    /// <summary>Asleep (« mets-toi en veille »): hands-free listening ignores everything but « reviens ». Not remembered.</summary>
    [ObservableProperty]
    public partial bool Asleep { get; set; }

    partial void OnAsleepChanged(bool value)
    {
        AppLog.Write(value ? "commands: asleep" : "commands: awake");
        Report(value ? "asleep" : "awake");
    }

    /// <summary>The short notice of a command that ran (empty: hidden).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasCommandNotice))]
    public partial string CommandNotice { get; set; } = "";

    public bool HasCommandNotice => CommandNotice.Length > 0;

    /// <summary>The command list is shown (« quelles sont les commandes »), until closed.</summary>
    [ObservableProperty]
    public partial bool CommandHelpOpen { get; set; }

    public IReadOnlyList<CommandLine> CommandList { get; } = VoiceCommands.All
        .Select(c => new CommandLine(c.Label, string.Join(", ", c.AllPhrases.Select(p => $"« {p} »")))).ToList();

    /// <summary>The ⏸ / ▶ button next to Arrêter.</summary>
    [RelayCommand]
    private void TogglePauseAnswer() => RunCommand(AnswerPaused ? VoiceCommands.Continue : VoiceCommands.Pause, "window");

    /// <summary>« Réveiller » on the sleep banner.</summary>
    [RelayCommand]
    private void WakeUp() => RunCommand(VoiceCommands.Wake, "window");

    /// <summary>« Liste » in Réglages: the command list, as « quelles sont les commandes ».</summary>
    [RelayCommand]
    private void RunHelp() => RunCommand(VoiceCommands.Help, "window");

    [RelayCommand]
    private void CloseCommandHelp() => CommandHelpOpen = false;

    // ---- Running a command ---------------------------------------------------------------------------------------

    /// <summary>Runs a command exactly as its window action does, shows the notice (spoken and control commands) and
    /// reports it. Returns the notice text: « Commande : … », or why nothing was done.</summary>
    internal string RunCommand(VoiceCommand command, string source, string? heard = null, double? confidence = null)
    {
        var (done, text) = Execute(command);
        var notice = done ? string.Format(Strings.Commands_Commande, text) : text;
        AppLog.Write($"command: {command.Name} from {source}{(heard is null ? "" : $" (heard \"{heard}\" {confidence:0.00})")} -> {notice}");
        Report("voice_command", new { name = command.Name, heard, confidence, source, done, notice });
        if (source != "window") ShowNotice(notice, sticky: command == VoiceCommands.Help && done);
        if (source is "model" or "transcript") Click();
        return notice;
    }

    private (bool Done, string Text) Execute(VoiceCommand c)
    {
        if (c == VoiceCommands.Pause)
        {
            if (AnswerPaused) return (false, Strings.Commands_DejaEnPause);
            if (!_pausedByBargeIn && !_speech.IsSpeaking && !_replay.IsReplaying) return (false, Strings.Commands_RienAMettreEnPause);
            _playback.Paused = true;
            _pausedAtTs = _time.GetTimestamp();
            _pausedByBargeIn = false;
            AnswerPaused = true;
            return (true, c.Label);
        }
        if (c == VoiceCommands.Continue)
        {
            if (!AnswerPaused && !_pausedByBargeIn) return (false, Strings.Commands_RienEnPause);
            ResumeVoice();
            return (true, c.Label);
        }
        if (c == VoiceCommands.Stop)
        {
            StopAnswer();
            return (true, c.Label);
        }
        if (c == VoiceCommands.Repeat)
        {
            var last = Exchanges.FirstOrDefault(e => e.HasAudio);
            if (last is null) return (false, Strings.Commands_AucuneReponseARepeter);
            if (!CanReplay) return (false, Strings.Commands_PasPendantUneReponse);
            Error = null;
            _replay.Play([ItemFor(last)]);
            return (true, c.Label);
        }
        if (c == VoiceCommands.NewConversation)
        {
            NewConversationCommand.Execute(null);
            return (true, c.Label);
        }
        if (c == VoiceCommands.NextVoice || c == VoiceCommands.PreviousVoice)
        {
            var list = Voices.Where(v => v.Group.Length > 0).ToList();
            if (list.Count < 2) return (false, Strings.Commands_UneSeuleVoixDisponible);
            var i = list.FindIndex(v => v.Id == Voice);
            var next = list[((i < 0 ? 0 : i) + (c == VoiceCommands.NextVoice ? 1 : list.Count - 1)) % list.Count];
            Voice = next.Id;
            return (true, string.Format(Strings.Commands_Voix, next.Display));
        }
        if (c == VoiceCommands.ChangeAvatar || c == VoiceCommands.MaleHead || c == VoiceCommands.FemaleHead)
        {
            var head = c == VoiceCommands.MaleHead ? MaleHead
                : c == VoiceCommands.FemaleHead ? FemaleHead
                : _faceModelPath is not null ? _builtInHead
                : _builtInHead == MaleHead ? FemaleHead : MaleHead;
            _ = UseBuiltInFaceModelCommand.ExecuteAsync(head);
            return (true, head == MaleHead ? Strings.Commands_VisageHomme : Strings.Commands_VisageFemme);
        }
        if (c == VoiceCommands.Sleep)
        {
            if (!Listening) return (false, Strings.Commands_LaVeilleDemandeLEcoute);
            Asleep = true;
            return (true, c.Label);
        }
        if (c == VoiceCommands.Wake)
        {
            if (!Asleep) return (false, Strings.Commands_DejaALEcoute);
            Asleep = false;
            return (true, c.Label);
        }
        if (c == VoiceCommands.ExpandWebView || c == VoiceCommands.ShrinkWebView || c == VoiceCommands.CloseWebView)
        {
            if (!WebView.Visible) return (false, Strings.Commands_AucunePageAffichee);
            if (c == VoiceCommands.CloseWebView) HideWebView();
            else SetWebViewExpanded(c == VoiceCommands.ExpandWebView);
            return (true, c.Label);
        }
        if (c == VoiceCommands.Help)
        {
            CommandHelpOpen = true;
            return (true, c.Label);
        }
        return (false, Strings.Commands_CommandeInconnue);
    }

    private void ShowNotice(string text, bool sticky)
    {
        CommandNotice = text;
        _noticeTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _noticeTimer.Stop();
        _noticeTimer.Tick -= OnNoticeTick;
        _noticeTimer.Tick += OnNoticeTick;
        if (!sticky) _noticeTimer.Start();
    }

    private void OnNoticeTick(object? sender, EventArgs e)
    {
        _noticeTimer?.Stop();
        CommandNotice = "";
    }

    private static byte[]? _clickWav;

    /// <summary>A soft 30 ms click on its own output, so it plays even while the answer is paused and never queues
    /// behind it.</summary>
    private static void Click()
    {
        try
        {
            _clickWav ??= MakeClick();
            new SoundPlayer(new MemoryStream(_clickWav)).Play();
        }
        catch (Exception e) when (e is InvalidOperationException or IOException or TimeoutException)
        {
            Trace.WriteLine($"[commands] click: {e.Message}");
        }
    }

    private static byte[] MakeClick()
    {
        const int rate = 16000;
        var n = rate * 30 / 1000;
        var samples = new float[n];
        for (var i = 0; i < n; i++)
            samples[i] = (float)(0.25 * Math.Sin(2 * Math.PI * 1400 * i / rate) * Math.Sin(Math.PI * i / n)); // smooth edges
        return WavEncoder.Encode16BitMono(samples, rate);
    }

    // ---- Pause, resume and barge-in ------------------------------------------------------------------------------

    /// <summary>The user started speaking over the answer: it goes quiet until what they say is understood.</summary>
    private void PauseForBargeIn()
    {
        if (_playback.Paused) return; // already paused by the user
        _playback.Paused = true;
        _pausedAtTs = _time.GetTimestamp();
        _pausedByBargeIn = true;
    }

    /// <summary>When the voice was last paused (<see cref="TimeProvider.GetTimestamp"/>): the mixer's clock stands still
    /// from then, so what had started playing by then is what the user heard.</summary>
    private long _pausedAtTs;

    /// <summary>The answer in progress or last given: what a newer question needs to know to keep it in the conversation
    /// when it is cut off while read aloud (see <see cref="KeepInterruptedTurn"/>).</summary>
    private sealed class AnswerState(string messageId, AskContext ask, bool conversationOn)
    {
        public string MessageId { get; } = messageId;
        public AskContext Ask { get; } = ask;
        public bool ConversationOn { get; } = conversationOn;
        public string Question { get; set; } = "";
        public string Full { get; set; } = "";
        /// <summary>Its number in the conversation's turns, once the answer was complete and recorded.</summary>
        public int? TurnNumber { get; set; }
        public bool Interrupted { get; set; }
    }

    private AnswerState? _answer;

    /// <summary>A newer question replaces an answer that was being read aloud: the conversation keeps the question and
    /// only what the user heard of the answer, ending « … (interrompu) », so « non, attends » has its context. Nothing
    /// heard: no turn of its own. Called before the newer question takes its history.</summary>
    private void KeepInterruptedTurn(long heardAtTs)
    {
        if (_answer is not { Interrupted: false } a) return;
        a.Interrupted = true; // whatever it still produces is a replaced answer: no full turn for it
        if (!a.ConversationOn || a.Ask.History is null || a.Question.Length == 0) return;
        var kept = InterruptedTurn.Kept(_speech.PlayedText(a.MessageId, heardAtTs), a.Full);
        if (kept is null) return;
        var done = a.TurnNumber is { } turn
            ? _library.AmendTurn(a.Ask, turn, kept)
            : _library.AddTurn(a.Ask, new ConversationTurn(a.Question, kept));
        AppLog.Write($"conversation: answer cut off, kept \"{(kept.Length > 120 ? kept[..120] + "…" : kept)}\" ({(done ? "turn updated" : "not recorded")})");
    }

    private void ResumeVoice()
    {
        _playback.Paused = false;
        _playback.Ducked = false;
        _pausedByBargeIn = false;
        AnswerPaused = false;
    }

    /// <summary>The voice was stopped: nothing is paused any more (stopping unpauses the mixer).</summary>
    private void ClearPause()
    {
        _pausedByBargeIn = false;
        AnswerPaused = false;
    }

    /// <summary>The spoken « stop »: like Arrêter for the answer (voice and generation), but hands-free listening stays
    /// on, or the user could not speak to the assistant again.</summary>
    private void StopAnswer()
    {
        _replay.Stop();
        StopVoice();
        CancelAnswer();
    }

    // ---- Recognizing a recording -----------------------------------------------------------------------------------

    /// <summary>The command a recording is, if the model hears exactly one, confidently; null otherwise (and when the
    /// option is off, the model unavailable, or the recording has more than 3 s of speech).</summary>
    private async Task<(VoiceCommand? Command, string Heard, double Confidence)> RecognizeCommandAsync(
        List<float[]> frames, int rate, double silenceMs)
    {
        if (!VoiceCommandsEnabled || !CommandModelAvailable || frames.Count == 0) return (null, "", 0);
        var speechMs = frames.Sum(f => f.Length) * 1000.0 / rate - silenceMs;
        if (speechMs > VoiceCommands.MaxSpeechMs) return (null, "", 0);
        var thresholds = new Dictionary<string, double>(_commandTraining.Thresholds, StringComparer.OrdinalIgnoreCase);
        return await Task.Run(() =>
        {
            var sw = Stopwatch.StartNew();
            var words = _commandRecognizer.Recognize(Resampler.To16kMono(frames, rate));
            var match = VoiceCommands.Match(words, thresholds);
            var heard = string.Join(' ', words.Select(w => w.Word));
            var confidence = words.Count == 0 ? 0 : words.Min(w => w.Confidence);
            AppLog.Write($"command check: \"{heard}\" ({string.Join(" ", words.Select(w => w.Confidence.ToString("0.00")))}) -> {match?.Name ?? "none"} in {sw.ElapsedMilliseconds} ms");
            return (match, heard, confidence);
        });
    }

    /// <summary>A hands-free recording: a command runs at once; otherwise (awake) it is a question, which drops the answer
    /// it interrupted. Asleep, only « reviens » is heard.</summary>
    /// <param name="overAssistant">The speech started while the assistant was speaking (a barge-in, or its own voice
    /// coming back): the recording is transcribed first, and dropped when that is empty or what the assistant was saying.</param>
    /// <param name="speechStartTs">When the speech started (<see cref="TimeProvider.GetTimestamp"/>), to find what the
    /// assistant was saying then.</param>
    private async Task HandleHandsFreeRecordingAsync(List<float[]> frames, int rate, long stop, ControlQuestion? control,
        double silenceMs, bool interrupt, bool overAssistant = false, long speechStartTs = 0,
        Task<CompletionResult>? earlyTranscript = null)
    {
        // During the onboarding every recording is a reply (voice commands do not run, except in their own training).
        if (_onboarding.IsOpen && Mode == PipelineMode.Answer && !Asleep)
        {
            Task<CompletionResult>? replyTranscript = earlyTranscript;
            if (overAssistant)
            {
                // Over the assistant's voice: its own echo is not a reply.
                replyTranscript ??= StartTranscript(frames, rate);
                var (echo, heardText) = await IsOwnVoiceAsync(replyTranscript, speechStartTs);
                if (echo)
                {
                    AppLog.Write($"echo: recording over the assistant dropped during the onboarding, heard \"{heardText}\"");
                    Report("speech_rejected_echo", new { text = heardText });
                    if (_pausedByBargeIn) ResumeVoice();
                    else if (!_playback.Paused) _playback.Ducked = false;
                    control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "echo", Answer = heardText.Length > 0 ? heardText : null });
                    return;
                }
            }
            // The reply replaces whatever the assistant was still saying.
            if (interrupt || _pausedByBargeIn || AnswerPaused) StopVoice();
            var (takenByOnboarding, startedForOnboarding) = await HandleOnboardingInputAsync(frames, rate, null, control, replyTranscript);
            if (takenByOnboarding) return;
            earlyTranscript = startedForOnboarding;
        }
        var (command, heard, confidence) = await RecognizeCommandAsync(frames, rate, silenceMs);
        if (command is not null && (!Asleep || command == VoiceCommands.Wake))
        {
            // Pause, continue and stop decide about the interrupted answer; any other command lets it go on.
            var resume = _pausedByBargeIn && command != VoiceCommands.Pause && command != VoiceCommands.Continue && command != VoiceCommands.Stop;
            var notice = RunCommand(command, "model", heard, confidence);
            if (resume && _pausedByBargeIn) ResumeVoice();
            else if (!_playback.Paused) _playback.Ducked = false; // a command that lets the answer go on
            control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "command", Answer = notice });
            return;
        }
        if (Asleep)
        {
            AppLog.Write("commands: asleep, recording ignored");
            if (_pausedByBargeIn) ResumeVoice();
            else if (!_playback.Paused) _playback.Ducked = false;
            control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "asleep" });
            return;
        }
        Task<CompletionResult>? transcript = null;
        if (overAssistant && Mode == PipelineMode.Answer)
        {
            // Over the assistant's voice: its own echo or a noise is not a question, and is never answered from the
            // audio. The transcript decides, and the answer then reuses it.
            transcript = earlyTranscript ?? StartTranscript(frames, rate);
            var (echo, heardText) = await IsOwnVoiceAsync(transcript, speechStartTs);
            if (echo)
            {
                AppLog.Write($"echo: recording over the assistant dropped, heard \"{heardText}\"");
                Report("speech_rejected_echo", new { text = heardText });
                if (_pausedByBargeIn) ResumeVoice(); // it was only the assistant's voice: the answer goes on
                else if (!_playback.Paused) _playback.Ducked = false;
                control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "echo", Answer = heardText.Length > 0 ? heardText : null });
                return;
            }
        }
        if (interrupt || _pausedByBargeIn || AnswerPaused)
        {
            _replay.Stop();
            // What the user heard of the answer: what had started by the moment the voice went quiet.
            if (!_replayForVad) KeepInterruptedTurn(_pausedAtTs != 0 ? _pausedAtTs : _time.GetTimestamp());
            StopVoice(); // a new question replaces the interrupted (or paused) answer
        }
        var question = transcript ?? earlyTranscript;
        PlayAcknowledgement(question);
        _ = ProcessAudioAsync(frames, rate, stop, control, question);
    }

    /// <summary>A hands-free question was submitted: a short reaction plays at once, ahead of the answer (its chunks follow
    /// it). Not for a transcript that is exactly a voice command, nor when reading aloud or Répondre is off or no clip is
    /// ready.</summary>
    private void PlayAcknowledgement(Task<CompletionResult>? transcript)
    {
        if (!AcknowledgeEnabled || !SpeakAnswers || Mode != PipelineMode.Answer || Asleep || _registration.IsOpen || _onboarding.IsOpen) return;
        if (transcript is { IsCompletedSuccessfully: true } done && IsTranscriptCommand(done.Result.Text, out _)) return;
        if (_ack.Next(SynthesisVoice()) is not { } clip) return;
        _speech.PlayClip(clip.Samples);
        AppLog.Write($"acknowledged: \"{clip.Phrase}\"");
        Report("acknowledged", new { phrase = clip.Phrase });
    }

    /// <summary>A pause began in hands-free mode: with Whisper, transcribe the recording so far now, so the transcript is
    /// ready when the pause ends and its ending can shorten or extend the pause (capture thread).</summary>
    private void StartEarlyTranscript(VoiceActivityDetector vad, VadResult pause)
    {
        if (!UseWhisper || !_pipeline.WhisperAvailable || Mode != PipelineMode.Answer || Asleep || pause.Frames is not { Count: > 0 } frames) return;
        var rate = _mic.SampleRate;
        var serial = pause.PauseSerial;
        // The turn waits for this transcript (a little): it can still extend the pause, and the question needs it anyway.
        // Held before it starts, so a transcript that settles at once cannot release a hold not yet set.
        vad.HoldPause(serial);
        _early.Start(serial, ct => StartTranscript(frames.ToList(), rate, ct),
            (s, result) => AdjustPause(vad, s, result.Text),
            s => vad.ReleasePause(s)); // however it ended: the turn no longer waits for it
    }

    /// <summary>The early transcript is in: a finished sentence ends the turn at the short pause, a word that announces
    /// more extends it. A transcript for a pause that is over (the speech resumed) changes nothing.</summary>
    private void AdjustPause(VoiceActivityDetector vad, int serial, string transcript)
    {
        var end = TurnEnding.Classify(transcript);
        AppLog.Write($"turn: early transcript \"{transcript}\" ({end}) arrived {vad.SilenceMs:0} ms into the pause (needs {vad.RequiredPauseMs:0}; short {vad.ShortPauseMs:0}, long {vad.LongPauseMs:0})");
        if (end == TurnEnd.Unknown || _vad != vad) return;
        var ms = end == TurnEnd.Finished ? vad.ShortPauseMs : Math.Max(vad.LongPauseMs, Settings.TurnContinuesPauseMs);
        if (Math.Abs(ms - vad.RequiredPauseMs) < 1 || !vad.TrySetPauseOverride(serial, ms)) return;
        AppLog.Write($"turn: \"{transcript}\" is {(end == TurnEnd.Finished ? "finished" : "not over")}, pause {ms:0} ms");
        Report("pause_adjusted", new { reason = end == TurnEnd.Finished ? "finished" : "continues", pause_ms = Math.Round(ms), text = transcript });
    }

    /// <summary>How far before the speech started the assistant's words still count as what the microphone heard:
    /// the sound takes a moment to leave the speakers, cross the room and be detected.</summary>
    private static readonly TimeSpan EchoLookBack = TimeSpan.FromSeconds(2.4);

    /// <summary>Starts transcribing a recording (Whisper when it is the chosen transcriber, else Gemma).</summary>
    private Task<CompletionResult> StartTranscript(List<float[]> frames, int rate, CancellationToken ct = default) =>
        Task.Run(() =>
        {
            var wav = WavEncoder.Encode16BitMono(Resampler.To16kMono(frames, rate), Resampler.ModelSampleRate);
            return _pipeline.TranscribeQuestionAsync(wav, UseWhisper, ct);
        }, ct);

    /// <summary>Whether what was heard over the assistant's voice is that voice: an empty or failed transcript, or one
    /// made of words the assistant was saying around then. Also returns the heard text.</summary>
    private async Task<(bool Echo, string Heard)> IsOwnVoiceAsync(Task<CompletionResult> transcript, long speechStartTs)
    {
        string heard;
        try
        {
            heard = (await transcript).Text.Trim();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            AppLog.Write($"echo: transcription failed ({e.Message}); the recording over the assistant is dropped");
            return (true, "");
        }
        var from = speechStartTs - (long)(EchoLookBack.TotalSeconds * _time.TimestampFrequency);
        var spoken = _speech.SpokenText(from, _time.GetTimestamp());
        return (EchoText.Matches(heard, spoken), heard);
    }

    /// <summary>A hands-free burst too short to be a question (the 500 ms knock filter): runs only if it is exactly one
    /// confident command, such as a quick « stop »; a knock or a breath gives the model nothing.</summary>
    private async Task HandleShortBurstAsync(List<float[]> frames, int rate, double silenceMs)
    {
        // During the onboarding no command runs. A short burst is exactly how a command is said, so while the training waits
        // for one (« stop », « pause »…) the burst is that sample; it used to run the command instead and never reach the training.
        if (_onboarding.IsOpen && Mode == PipelineMode.Answer && !Asleep)
        {
            if (_onboarding.AwaitsCommandSample)
            {
                AppLog.Write("onboarding: short burst taken as a command sample");
                await HandleOnboardingInputAsync(frames, rate, null, null, null);
            }
            return;
        }
        var (command, heard, confidence) = await RecognizeCommandAsync(frames, rate, silenceMs);
        if (command is null || (Asleep && command != VoiceCommands.Wake)) return;
        var notice = RunCommand(command, "model", heard, confidence);
        if (_injecting && Interlocked.Exchange(ref _injectedQuestion, null) is { } control)
            control.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "command", Answer = notice });
    }

    /// <summary>A push-to-record recording: a command runs at once, otherwise it is sent as before.</summary>
    private async Task HandlePushRecordingAsync(List<float[]> frames, int rate, long stop, ControlQuestion? control)
    {
        var (command, heard, confidence) = await RecognizeCommandAsync(frames, rate, 0);
        if (command is not null)
        {
            var notice = RunCommand(command, "model", heard, confidence);
            control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "command", Answer = notice });
            return;
        }
        _ = ProcessAudioAsync(frames, rate, stop, control);
    }

    /// <summary>The transcript fallback: Gemma's transcript of a recording is exactly a command (« Arrête. », or any
    /// phrase when the model is missing).</summary>
    private bool IsTranscriptCommand(string transcript, out VoiceCommand command)
    {
        command = null!;
        if (!VoiceCommandsEnabled || VoiceCommands.MatchText(transcript) is not { } c) return false;
        if (Asleep && c != VoiceCommands.Wake) return false;
        command = c;
        return true;
    }

    // ---- Training --------------------------------------------------------------------------------------------------

    public const int TrainingSamples = 2;
    private readonly List<IReadOnlyList<RecognizedWord>> _trainingHeard = [];
    private bool _resumeListeningAfterTraining;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TrainingCommandText), nameof(TrainingCounter), nameof(TrainingRecordLabel))]
    public partial bool IsTrainingCommands { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TrainingCommandText), nameof(TrainingCounter))]
    public partial int TrainingIndex { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(TrainingCounter))]
    public partial int TrainingSample { get; set; }

    [ObservableProperty]
    public partial string TrainingMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool TrainingBusy { get; set; }

    private VoiceCommand TrainingCommand => VoiceCommands.All[Math.Clamp(TrainingIndex, 0, VoiceCommands.All.Count - 1)];
    public string TrainingCommandText => string.Format(Strings.Commands_Dis, TrainingCommand.Phrases[0]);
    public string TrainingCounter => string.Format(Strings.Commands_CommandeEssai, TrainingIndex + 1, VoiceCommands.All.Count, Math.Min(TrainingSample + 1, TrainingSamples), TrainingSamples);
    public string TrainingRecordLabel => IsRecording && IsTrainingCommands ? Strings.Common_Arreter : Strings.Main_Enregistrer;

    /// <summary>« Entraîner les commandes »: each command said twice with the record button. Hands-free pauses meanwhile.</summary>
    [RelayCommand]
    private void StartCommandTraining()
    {
        if (IsTrainingCommands || IsRecording || IsProcessing || IsEnrolling) return;
        if (!CommandModelAvailable)
        {
            ShowProblem(string.Format(Strings.Commands_EntrainementImpossible, CommandModelStatus));
            return;
        }
        Error = null;
        _speech.Stop();
        ClearPause();
        _trainingHeard.Clear();
        TrainingIndex = 0;
        TrainingSample = 0;
        TrainingMessage = Strings.Commands_AppuieSurEnregistrerDisLa;
        _resumeListeningAfterTraining = Listening;
        if (Listening) Listening = false;
        IsTrainingCommands = true;
    }

    [RelayCommand]
    private void RecordCommandSample()
    {
        if (!IsTrainingCommands || TrainingBusy) return;
        if (IsRecording) StopRecording();
        else StartRecording();
        OnPropertyChanged(nameof(TrainingRecordLabel));
    }

    /// <summary>Passe: the next command, keeping this one's threshold as it was.</summary>
    [RelayCommand]
    private void SkipCommandTraining()
    {
        if (!IsTrainingCommands || IsRecording) return;
        NextTrainingCommand(string.Format(Strings.Commands_Passee, TrainingCommand.Phrases[0]));
    }

    [RelayCommand]
    private void CancelCommandTraining()
    {
        if (!IsTrainingCommands) return;
        if (IsRecording)
        {
            _cancelRecording = true;
            StopRecording();
        }
        EndCommandTraining();
    }

    private void NextTrainingCommand(string message)
    {
        _trainingHeard.Clear();
        TrainingSample = 0;
        if (TrainingIndex + 1 >= VoiceCommands.All.Count)
        {
            EndCommandTraining();
            ShowNotice(string.Format(Strings.Commands_EntrainementTermineCommandesAjusteesA, _commandTraining.Thresholds.Count), sticky: false);
            return;
        }
        TrainingIndex++;
        TrainingMessage = message;
    }

    private void EndCommandTraining()
    {
        _trainingHeard.Clear();
        TrainingBusy = false;
        IsTrainingCommands = false;
        TrainingMessage = "";
        if (_resumeListeningAfterTraining && HandsFree) Listening = true;
        _resumeListeningAfterTraining = false;
    }

    /// <summary>One training sample from the window's record button.</summary>
    private async Task HandleTrainingRecordingAsync(List<float[]> frames, int rate)
    {
        TrainingBusy = true;
        try
        {
            var words = await Task.Run(() => _commandRecognizer.Recognize(Resampler.To16kMono(frames, rate)));
            _trainingHeard.Add(words);
            var heard = words.Count == 0 ? "rien" : string.Join(' ', words.Select(w => w.Word));
            if (_trainingHeard.Count < TrainingSamples)
            {
                TrainingSample = _trainingHeard.Count;
                TrainingMessage = string.Format(Strings.Commands_EntenduEncoreUneFois, heard);
                return;
            }
            var result = TrainCommand(TrainingCommand, _trainingHeard.ToList());
            if (result.Ok)
            {
                NextTrainingCommand(string.Format(Strings.Commands_ReconnueSeuil, TrainingCommand.Phrases[0], result.Threshold));
                return;
            }
            _trainingHeard.Clear();
            TrainingSample = 0;
            TrainingMessage = string.Format(Strings.Commands_PasReconnueEntendu, heard)
                + (result.Suggestions.Count > 0 ? string.Format(Strings.Commands_EssaiePlutotOuPasse, string.Join(", ", result.Suggestions.Select(s => $"« {s} »"))) : Strings.Commands_RecommenceOuPasse);
        }
        finally
        {
            TrainingBusy = false;
        }
    }

    /// <summary>Trains one command from what was heard in its samples, saves the thresholds. Also used by the control point.</summary>
    internal CommandTraining.Result TrainCommand(VoiceCommand command, IReadOnlyList<IReadOnlyList<RecognizedWord>> heard)
    {
        var result = _commandTraining.Train(command, heard);
        AppLog.Write($"commands: trained {command.Name}: {string.Join(" | ", result.Samples.Select(s => $"\"{s.Heard}\" {s.Confidence:0.00}"))} -> {(result.Ok ? $"threshold {result.Threshold:0.00}" : "not recognized")}");
        if (result.Ok)
        {
            try
            {
                _commandTraining.Save(_commandTrainingPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ShowProblem(string.Format(Strings.Commands_EntrainementNonEnregistre, e.Message), e.Message);
            }
        }
        return result;
    }

    /// <summary>The control point's training: recognizes each sample (16 kHz mono) then trains.</summary>
    internal CommandTraining.Result TrainCommandFromSamples(VoiceCommand command, IReadOnlyList<float[]> samples16k)
    {
        if (!CommandModelAvailable) throw new InvalidOperationException(CommandModelStatus);
        return TrainCommand(command, samples16k.Select(s => _commandRecognizer.Recognize(s)).ToList());
    }

    /// <summary>The trained threshold of a command, or null (default).</summary>
    internal double? TrainedThreshold(VoiceCommand command) =>
        _commandTraining.Thresholds.TryGetValue(command.Name, out var t) ? t : null;
}
