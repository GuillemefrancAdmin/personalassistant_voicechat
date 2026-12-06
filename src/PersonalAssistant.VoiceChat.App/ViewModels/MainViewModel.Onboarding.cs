using System.Net.Http;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Onboarding;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Tts;
using OnboardingVoice = PersonalAssistant.VoiceChat.Core.Onboarding.VoiceOption;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>The spoken onboarding that follows a new profile (see the voice-onboarding capability). The flow is
/// <see cref="VoiceOnboarding"/>; this part gives it a voice (the assistant says each line), ears (the next recording or text
/// question is the reply), a banner in the window, timers, and the places its effects go: the person's settings and card, the
/// memory, the voice commands' training.</summary>
public sealed partial class MainViewModel
{
    private VoiceOnboarding _onboarding = null!;
    private LiteLlmClient _llm = null!;
    private readonly SemaphoreSlim _onboardingGate = new(1, 1);
    private DispatcherTimer? _onboardingTimer;
    private int _onboardingTimerVersion;
    /// <summary>The people offered to finish their paused onboarding in this session (it is offered once each).</summary>
    private readonly HashSet<string> _onboardingOffered = [];

    /// <summary>How long a question waits for a reply, from when the assistant has finished speaking, and the offer to resume.</summary>
    private static readonly TimeSpan OnboardingWait = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan OnboardingOfferWait = TimeSpan.FromSeconds(30);
    /// <summary>How long a command sample waits for its transcript (which only looks for « passer », « plus tard », « annuler »).</summary>
    private static readonly TimeSpan TranscriptWait = TimeSpan.FromSeconds(4);

    /// <summary>What the step list calls the offer to resume, for the banner and for agents.</summary>
    public const string OnboardingOfferId = "offer";

    private void InitOnboarding() => _onboarding = new VoiceOnboarding(Settings, new OnboardingHost(this));

    // ---- What the app gives the flow ------------------------------------------------------------------------------

    private sealed class OnboardingHost(MainViewModel vm) : IOnboardingHost
    {
        public AssistantIdentity Identity => vm.PersonaOf(vm._onboarding.ProfileId).Assistant;

        public IReadOnlyList<OnboardingVoice> Voices =>
            [.. vm.Voices.Select(v => new OnboardingVoice(v.Id, v.Display.Split(" (")[0]))];

        public bool CommandsAvailable => vm.VoiceCommandsEnabled && vm.CommandModelAvailable;

        public Task<string?> ExtractNameAsync(string said, CancellationToken ct) => vm._pipeline.ExtractFirstNameAsync(said, ct);

        public Task<string?> WriteCharacterAsync(string said, CancellationToken ct) => vm._pipeline.WriteCharacterAsync(said, ct);

        public CommandTraining.Result TrainCommand(VoiceCommand command, IReadOnlyList<IReadOnlyList<RecognizedWord>> heard) =>
            vm.TrainCommand(command, heard);
    }

    // ---- What the window shows ------------------------------------------------------------------------------------

    /// <summary>"" when no onboarding is open, <see cref="OnboardingOfferId"/> during the offer to resume, else the step's id.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(OnboardingOpen), nameof(OnboardingIsOffer), nameof(OnboardingCanSkip), nameof(OnboardingTitle))]
    public partial string OnboardingStepId { get; set; } = "";

    /// <summary>The question asked now, or the command to say.</summary>
    [ObservableProperty]
    public partial string OnboardingQuestion { get; set; } = "";

    /// <summary>The last line the assistant said during the onboarding.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasOnboardingSaid))]
    public partial string OnboardingSaid { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(OnboardingTitle))]
    public partial string OnboardingName { get; set; } = "";

    public bool HasOnboardingSaid => OnboardingSaid.Length > 0;
    public bool OnboardingOpen => OnboardingStepId.Length > 0;
    public bool OnboardingIsOffer => OnboardingStepId == OnboardingOfferId;
    /// <summary>« Passer » and « Annuler » are shown during the steps; the offer has its own three buttons.</summary>
    public bool OnboardingCanSkip => OnboardingOpen && !OnboardingIsOffer;

    public string OnboardingTitle => OnboardingStepId switch
    {
        OnboardingOfferId => string.Format(Strings.Onboarding_FinirDeFaireConnaissance, OnboardingName),
        OnboardingSteps.About => string.Format(Strings.Onboarding_FaireConnaissanceAvec, OnboardingName),
        OnboardingSteps.Assistant => Strings.Onboarding_FaireConnaissanceLAssistant,
        OnboardingSteps.Commands => Strings.Onboarding_FaireConnaissanceLesCommandesVocales,
        _ => "",
    };

    /// <summary>What an agent reads in the state: who, the step (or "offer") and the question.</summary>
    internal ControlOnboarding? ControlOnboardingInfo => !OnboardingOpen ? null
        : new(_onboarding.ProfileId, _onboarding.FirstName, OnboardingStepId, _onboarding.Question);

    private void SyncOnboarding()
    {
        OnboardingName = _onboarding.FirstName ?? "";
        OnboardingQuestion = _onboarding.Question ?? "";
        OnboardingStepId = !_onboarding.IsOpen ? "" : _onboarding.IsOffering ? OnboardingOfferId : _onboarding.StepId ?? "";
    }

    // ---- The banner's buttons: each says what a spoken reply says -------------------------------------------------

    [RelayCommand]
    private Task AcceptOnboarding() => ReplyOnboardingAsync("oui");

    /// <summary>« Plus tard »: during a step it pauses; to the offer it declines until the next session.</summary>
    [RelayCommand]
    private Task LaterOnboarding() => ReplyOnboardingAsync("plus tard");

    [RelayCommand]
    private Task NeverOnboarding() => ReplyOnboardingAsync("ne me le demande plus");

    [RelayCommand]
    private Task SkipOnboarding() => ReplyOnboardingAsync("passer");

    [RelayCommand]
    private Task CancelOnboarding() => ReplyOnboardingAsync("annuler");

    private async Task ReplyOnboardingAsync(string said)
    {
        await _onboardingGate.WaitAsync();
        try
        {
            if (!_onboarding.IsOpen) return;
            var asked = _onboarding.Question;
            var askedStep = OnboardingStepId;
            await ApplyOnboardingTurnAsync(await _onboarding.HearAsync(said), asked, askedStep);
        }
        finally
        {
            _onboardingGate.Release();
        }
    }

    // ---- Starting ---------------------------------------------------------------------------------------------------

    /// <summary>Starts the onboarding for a voice, making it the active profile. <paramref name="step"/>: start at that step (and
    /// run the later ones), else at the first not done. Returns why it cannot start, or null.</summary>
    internal async Task<string?> StartOnboardingAsync(string id, string? step, bool announce = true)
    {
        if (step is not null && !OnboardingSteps.IsKnown(step))
            return $"Unknown step \"{step}\": use {string.Join(", ", OnboardingSteps.All)}.";
        var profile = _speakers.Store?.Profiles.FirstOrDefault(p => p.Id == id);
        if (profile is null) return $"No voice has the id \"{id}\".";
        if (IsEnrolling) return "The window's voice enrolment is open: finish or cancel it first.";
        if (_registration.IsOpen) return "A voice registration is open: finish or cancel it first.";
        if (Mode != PipelineMode.Answer) return "The onboarding needs the Répondre mode: it listens for the person's replies.";
        await _onboardingGate.WaitAsync();
        try
        {
            if (_onboarding.IsOpen) FinishOnboarding(_onboarding.Cancel().Ended ?? OnboardingOutcome.Cancelled, _onboarding.ProfileId!, _onboarding.FirstName ?? "");
            _speech.Stop();
            ApplyProfile(id, "onboarding");
            _previousSpeakerId = null;
            _onboardingOffered.Add(id);
            var turn = _onboarding.Start(id, profile.Name, KeptSettings(id)?.Onboarding, step, announce);
            AppLog.Write($"onboarding: started for {profile.Name} at {_onboarding.StepId}");
            await ApplyOnboardingTurnAsync(turn, null);
            return null;
        }
        finally
        {
            _onboardingGate.Release();
        }
    }

    /// <summary>« Faire connaissance » on a profile in Voix reconnues.</summary>
    internal async Task StartOnboardingFromWindowAsync(string id)
    {
        if (await StartOnboardingAsync(id, null) is { } problem) ShowError(problem);
    }

    /// <summary>A profile was just created (spoken registration or the window's enrolment): its onboarding starts, when there is a
    /// way to talk to the person (Répondre mode).</summary>
    private async Task StartOnboardingForNewProfileAsync(string id)
    {
        if (Mode != PipelineMode.Answer)
        {
            AppLog.Write("onboarding: not started for the new profile (Répondre mode is off)");
            return;
        }
        if (await StartOnboardingAsync(id, null) is { } problem) AppLog.Write($"onboarding: not started for the new profile: {problem}");
    }

    /// <summary>After an answer to a recognised person whose onboarding was paused: whether to offer to finish it (once per session).</summary>
    private bool ShouldOfferOnboarding(SpeakerResult? speaker) =>
        speaker is { Known: true, Id: { } id } && !_onboardingOffered.Contains(id)
        && KeptSettings(id)?.Onboarding is { State: OnboardingProgress.Paused, IsFinished: false }
        && !_onboarding.IsOpen && !_registration.IsOpen && !IsEnrolling && Mode == PipelineMode.Answer;

    /// <summary>Waits for the answer to be said, then offers to finish the onboarding, unless something else came meanwhile.</summary>
    private async Task OfferOnboardingWhenQuietAsync(string id, string name, string answerId)
    {
        await Task.Delay(300);
        var until = _time.GetTimestamp() + 90 * _time.TimestampFrequency;
        while (_speech.IsSpeaking && _time.GetTimestamp() < until) await Task.Delay(200);
        await _dispatcher.InvokeAsync(async () =>
        {
            if (_onboardingOffered.Contains(id) || _onboarding.IsOpen || _registration.IsOpen || IsEnrolling || IsProcessing || IsRecording
                || VadState == VadState.Speech || _currentMessageId != answerId || Mode != PipelineMode.Answer) return;
            await _onboardingGate.WaitAsync();
            try
            {
                _onboardingOffered.Add(id);
                var turn = _onboarding.Offer(id, name, KeptSettings(id)?.Onboarding);
                AppLog.Write($"onboarding: resume offered to {name}");
                await ApplyOnboardingTurnAsync(turn, null);
            }
            finally
            {
                _onboardingGate.Release();
            }
        }).Task.Unwrap();
    }

    // ---- A recording or a text question while the onboarding is open ------------------------------------------------

    /// <summary>The next question is the person's reply. Returns whether it was taken (false: the reply to the offer was an ordinary
    /// question, which goes on to be answered; its transcript, if one was made, is given back so it is not made twice).</summary>
    private async Task<(bool Taken, Task<CompletionResult>? Transcript)> HandleOnboardingInputAsync(
        List<float[]>? frames, int sampleRate, string? textQuestion, ControlQuestion? control, Task<CompletionResult>? transcript)
    {
        await _onboardingGate.WaitAsync();
        try
        {
            if (!_onboarding.IsOpen) return (false, transcript);
            var asked = _onboarding.Question;
            var askedStep = OnboardingStepId;
            string? heard = textQuestion;
            OnboardingTurn turn;
            if (frames is not null && textQuestion is null && _onboarding.AwaitsCommandSample && _commandRecognizer is { } recognizer)
            {
                // A command sample: what the command model hears is what trains it. But that model only knows a few words, so it
                // will take « plus tard » for one of them: the transcript is read too, and « passer », « plus tard » and
                // « annuler » steer the onboarding whatever it heard.
                transcript ??= StartTranscript(frames, sampleRate);
                var words = await Task.Run(() => recognizer.Recognize(Resampler.To16kMono(frames, sampleRate)));
                AppLog.Write($"onboarding: command sample heard \"{string.Join(' ', words.Select(w => w.Word))}\"");
                var said = transcript.IsCompleted ? transcript : await Task.WhenAny(transcript, Task.Delay(TranscriptWait)) == transcript ? transcript : null;
                var transcribed = said is null ? "" : (await TranscriptTextAsync(said)).Trim();
                var steer = OnboardingReplies.Control(transcribed);
                AppLog.Write($"onboarding: command sample transcribed \"{transcribed}\" ({(said is null ? "no transcript in time" : "ok")}) -> {steer}");
                if (steer is OnboardingControl.Skip or OnboardingControl.Later or OnboardingControl.Cancel) heard = transcribed;
                turn = steer is OnboardingControl.Skip or OnboardingControl.Later or OnboardingControl.Cancel
                    ? await _onboarding.HearAsync(heard!)
                    : await _onboarding.HearCommandAsync(words);
            }
            else
            {
                if (heard is null)
                {
                    transcript ??= StartTranscript(frames!, sampleRate);
                    heard = await TranscriptTextAsync(transcript);
                }
                heard = heard.Trim();
                if (heard.Length == 0)
                {
                    // Nothing was made out (noise, a breath): wait for the real reply.
                    control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "empty" });
                    return (true, transcript);
                }
                AppLog.Write($"onboarding: heard \"{heard}\" at {OnboardingStepId}");
                turn = await _onboarding.HearAsync(heard);
            }
            await ApplyOnboardingTurnAsync(turn, asked, askedStep);
            if (turn.Ended == OnboardingOutcome.Question) return (false, transcript); // an ordinary question after all
            control?.Done.TrySetResult(new QuestionResult
            {
                Id = control.Id, Status = "onboarding", Question = heard, Answer = string.Join(' ', turn.Say.Where(u => u.VoiceId is null).Select(u => u.Text)),
            });
            return (true, transcript);
        }
        finally
        {
            _onboardingGate.Release();
        }
    }

    private async Task<string> TranscriptTextAsync(Task<CompletionResult> transcript)
    {
        try
        {
            return (await transcript.ConfigureAwait(true)).Text;
        }
        catch (Exception e) when (e is ModelException or HttpRequestException or OperationCanceledException)
        {
            AppLog.Write($"onboarding: transcription failed: {e.Message}");
            return "";
        }
    }

    // ---- Turns --------------------------------------------------------------------------------------------------------

    /// <summary>Carries out what the flow decided: its effects, the progress, the lines to say, the banner, the timer, the events.
    /// <paramref name="asked"/>: the question the reply answered (null for a start or a timer).</summary>
    private async Task ApplyOnboardingTurnAsync(OnboardingTurn turn, string? asked, string? askedStep = null)
    {
        var id = _onboarding.ProfileId;
        if (id is null) return;
        var name = _onboarding.FirstName ?? "";
        ApplyOnboardingEffects(id, name, turn.Done);
        var progress = _onboarding.Progress;
        ChangeSettingsOf(id, s => s with { Onboarding = progress });
        if (asked is not null)
            Report("onboarding_answer", new { step = askedStep, question = asked, saved = turn.Done.Any(e => e is not StepFinished) });
        SayOnboarding(turn.Say, turn.Question);
        SyncOnboarding();
        if (turn.Ended is { } outcome)
        {
            FinishOnboarding(outcome, id, name);
            return;
        }
        if (_onboarding.IsOpen)
        {
            Report("onboarding_step", new { profile = id, name, step = OnboardingStepId, question = _onboarding.Question });
            ArmOnboardingTimer();
        }
        await Task.CompletedTask;
    }

    private void FinishOnboarding(OnboardingOutcome outcome, string id, string name)
    {
        _onboardingTimerVersion++;
        _onboardingTimer?.Stop();
        var done = _onboarding.Progress.Done.ToArray();
        SyncOnboarding();
        AppLog.Write($"onboarding: ended ({outcome.ToString().ToLowerInvariant()}) for {name}, steps done: {string.Join(", ", done)}");
        Report("onboarding_ended", new { profile = id, name, outcome = outcome.ToString().ToLowerInvariant(), steps_done = done });
    }

    /// <summary>The assistant says what the flow said: consecutive lines in the same voice are one message; a voice sample is its own.</summary>
    private void SayOnboarding(IReadOnlyList<Utterance> say, string? question)
    {
        var i = 0;
        while (i < say.Count)
        {
            var voice = say[i].VoiceId;
            var text = new List<string>();
            for (; i < say.Count && say[i].VoiceId == voice; i++) text.Add(say[i].Text);
            var line = string.Join(' ', text);
            // The banner shows the question on its own: what was said before it goes under it.
            if (voice is null) OnboardingSaid = question is not null && line.EndsWith(question, StringComparison.Ordinal) ? line[..^question.Length].Trim() : line;
            SpeakLine(line, voice);
        }
    }

    // ---- Effects --------------------------------------------------------------------------------------------------------

    private void ApplyOnboardingEffects(string id, string firstName, IReadOnlyList<OnboardingEffect> effects)
    {
        foreach (var effect in effects)
        {
            switch (effect)
            {
                case SetPersonSex e:
                    ChangeSettingsOf(id, s => s with { Sex = e.Sex });
                    break;
                case SaveAnswer e:
                    ChangeSettingsOf(id, s => s with { About = AddCardLine(s.About, e.Topic, e.Answer) });
                    _ = StoreOnboardingMemoryAsync(id, firstName, e.Question, e.Answer);
                    break;
                case SetAssistantName e:
                    ChangeSettingsOf(id, s => s with { AssistantName = e.Name });
                    break;
                case SetAssistantSex e:
                    // Its built-in head follows: a woman's face for a woman, a man's for a man.
                    ChangeSettingsOf(id, s => s with { AssistantSex = e.Sex, FaceBuiltIn = e.Sex == Sexes.Woman ? FemaleHead : MaleHead });
                    break;
                case SetAssistantCharacter e:
                    ChangeSettingsOf(id, s => s with { AssistantCharacter = e.Text });
                    break;
                case SetTutoiement e:
                    ChangeSettingsOf(id, s => s with { AssistantTutoiement = e.Tutoiement });
                    break;
                case SetVoice e:
                    ChangeSettingsOf(id, s => s with { Voice = e.VoiceId });
                    break;
            }
        }
    }

    /// <summary>The card with a line added: « travail : Je suis infirmière ». A card already at its limit is left as it is.</summary>
    internal static string? AddCardLine(string? card, string topic, string answer)
    {
        var line = $"{topic.Trim()} : {answer.Trim()}";
        var next = string.IsNullOrWhiteSpace(card) ? line : $"{card.TrimEnd()}\n{line}";
        return next.Length > MaxCardChars ? card : next;
    }

    /// <summary>Changes one person's settings: the active profile's in force at once (properties, face, voice), another's in their file.</summary>
    private void ChangeSettingsOf(string id, Func<PersonalSettings, PersonalSettings> change)
    {
        if (id == ActiveProfileId)
        {
            var before = _own;
            _own = change(before);
            if (_own.Voice != before.Voice && _own.Voice is { } voice) Voice = voice; // the property's own handlers warm the voice up and save
            if (_own.FaceBuiltIn != before.FaceBuiltIn) ShowBuiltInHead(_own.FaceBuiltIn);
            ShowIdentity();
            OnPropertyChanged(nameof(ActiveAbout));
            OnPropertyChanged(nameof(ActiveSex));
            QueueSave();
        }
        else
        {
            var current = KeptSettings(id) ?? _guest.ForNewPerson();
            _profileSettings.Set(id, change(current));
        }
        SpeakerProfiles.FirstOrDefault(p => p.Id == id)?.RefreshDetails();
    }

    /// <summary>Puts a built-in head on screen (unless the person uses an avatar file of their own).</summary>
    private void ShowBuiltInHead(string head)
    {
        _builtInHead = head == FemaleHead ? FemaleHead : MaleHead;
        if (_faceModelPath is null) _ = LoadFaceModelAsync(null);
    }

    private async Task StoreOnboardingMemoryAsync(string? profileId, string firstName, string question, string answer)
    {
        try
        {
            var sent = await OnboardingMemory.StoreAsync(_llm, Settings, firstName, question, answer, CancellationToken.None, profileId);
            AppLog.Write(sent ? $"onboarding: answer sent to the memory ({question})" : $"onboarding: answer not sent to the memory ({question})");
        }
        catch (Exception e)
        {
            AppLog.Write($"onboarding: memory failed: {e.Message}"); // never stops the onboarding
        }
    }

    // ---- The wait for a reply ---------------------------------------------------------------------------------------------

    /// <summary>The wait starts when the assistant has finished speaking, so a long line never eats the person's time.</summary>
    private void ArmOnboardingTimer()
    {
        var version = ++_onboardingTimerVersion;
        _onboardingTimer?.Stop();
        _ = ArmOnboardingTimerAsync(version);
    }

    private async Task ArmOnboardingTimerAsync(int version)
    {
        try
        {
            await Task.Delay(1500); // synthesis starts before anything is heard
            var until = _time.GetTimestamp() + 180 * _time.TimestampFrequency;
            while (_speech.IsSpeaking && _time.GetTimestamp() < until)
            {
                await Task.Delay(200);
                if (version != _onboardingTimerVersion) return;
            }
            await _dispatcher.InvokeAsync(() =>
            {
                if (version != _onboardingTimerVersion || !_onboarding.IsOpen) return;
                _onboardingTimer ??= new DispatcherTimer();
                _onboardingTimer.Stop();
                _onboardingTimer.Interval = _onboarding.IsOffering ? OnboardingOfferWait : OnboardingWait;
                _onboardingTimer.Tick -= OnOnboardingTimeout;
                _onboardingTimer.Tick += OnOnboardingTimeout;
                _onboardingTimer.Start();
            });
        }
        catch (Exception e) when (e is TaskCanceledException or InvalidOperationException)
        {
            // The app is closing.
        }
    }

    private async void OnOnboardingTimeout(object? sender, EventArgs e)
    {
        _onboardingTimer?.Stop();
        await _onboardingGate.WaitAsync();
        try
        {
            if (!_onboarding.IsOpen) return;
            await ApplyOnboardingTurnAsync(_onboarding.TimedOut(), null);
        }
        finally
        {
            _onboardingGate.Release();
        }
    }
}
