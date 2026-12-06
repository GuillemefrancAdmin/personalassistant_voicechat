using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Onboarding;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Text;
using PersonalAssistant.VoiceChat.Core.Tts;
using GreetingPhrases = PersonalAssistant.VoiceChat.Core.Text.StartupGreeting;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>The spoken registration of a new voice, and the greeting at launch. The state machine is
/// <see cref="VoiceRegistration"/>; this part gives it a voice (the assistant says each line), ears (the next recording
/// or text question is the reply), a banner in the window, and a place to save the new voice.</summary>
public sealed partial class MainViewModel
{
    private VoiceRegistration _registration = null!;
    private readonly List<byte[]> _registrationWavs = [];
    private readonly SemaphoreSlim _registrationGate = new(1, 1);
    private DispatcherTimer? _registrationTimer;
    /// <summary>The offer was made in this session (it is made once; « Plus tard » stops it until the next start).</summary>
    private bool _registrationOffered;

    /// <summary>« Demander le prénom »: the voice prints of the voices asked in this session that did not get a profile, so
    /// each is asked once (memory only, never written).</summary>
    private readonly List<float[]> _askedVoices = [];
    /// <summary>« Demander le prénom »: the voice print of the question that started the flow (whose voice the others must
    /// match), and the prints of that person's recordings kept for the new profile.</summary>
    private float[]? _registrationRef;
    private readonly List<SpeakerEmbedding> _registrationPrints = [];

    /// <summary>How long the offer waits for a reply, and each later step.</summary>
    private static readonly TimeSpan OfferWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StepWait = TimeSpan.FromSeconds(120);

    private void InitRegistration() =>
        _registration = new VoiceRegistration(EnrollSentences, name => EnrollNameProblem(name));

    // ---- What the window shows ------------------------------------------------------------------------------------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(RegistrationOpen), nameof(RegistrationCanCancel), nameof(RegistrationIsOffer), nameof(RegistrationIsConfirm),
        nameof(RegistrationIsReading), nameof(RegistrationTitle), nameof(RegistrationCounter), nameof(RegistrationIsNameQuestion), nameof(RegistrationShowsLater))]
    public partial RegistrationStep RegistrationState { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(RegistrationTitle))]
    public partial string RegistrationName { get; set; } = "";

    /// <summary>The sentence to read, while one is.</summary>
    [ObservableProperty]
    public partial string RegistrationSentence { get; set; } = "";

    /// <summary>The last line the assistant said during the registration.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasRegistrationSaid))]
    public partial string RegistrationSaid { get; set; } = "";

    public bool HasRegistrationSaid => RegistrationSaid.Length > 0;
    public bool RegistrationOpen => RegistrationState is not (RegistrationStep.Idle or RegistrationStep.Ended);
    /// <summary>« Annuler » is shown once the offer is accepted (until then « Plus tard » says the same).</summary>
    public bool RegistrationCanCancel => RegistrationOpen && !RegistrationIsOffer && !RegistrationIsNameQuestion;
    public bool RegistrationIsOffer => RegistrationState == RegistrationStep.Offered;
    /// <summary>« Demander le prénom »: the name is being asked (« Plus tard » and « Ne plus demander » are shown).</summary>
    public bool RegistrationIsNameQuestion => RegistrationState == RegistrationStep.AskingName && _registration.Mode == RegistrationMode.AskName;
    public bool RegistrationShowsLater => RegistrationIsOffer || RegistrationIsNameQuestion;
    public bool RegistrationIsConfirm => RegistrationState == RegistrationStep.ConfirmingName;
    public bool RegistrationIsReading => RegistrationState is RegistrationStep.Reading or RegistrationStep.Enrolling;
    public string RegistrationCounter => $"{Math.Min(_registration.SentenceIndex + 1, EnrollSentences.Count)}/{EnrollSentences.Count}";

    public string RegistrationTitle => RegistrationState switch
    {
        RegistrationStep.Offered => Strings.Registration_CreerUnProfilPourTa,
        RegistrationStep.AskingName => Strings.Registration_DisMoiTonPrenom,
        RegistrationStep.ConfirmingName => string.Format(Strings.Registration_JeTAppelleCEst, RegistrationName),
        RegistrationStep.Reading => string.Format(Strings.Registration_LisLaPhrase, RegistrationName, RegistrationCounter),
        RegistrationStep.Enrolling => string.Format(Strings.Registration_JeRetiensTaVoix, RegistrationName),
        RegistrationStep.ExtraSentence => string.Format(Strings.Registration_DisUnePhraseSurToi, RegistrationName),
        _ => "",
    };

    /// <summary>What an agent reads in the state: the step, the name, the sentence.</summary>
    internal ControlRegistration? ControlRegistrationInfo => !RegistrationOpen ? null : new(
        _registration.Step switch
        {
            RegistrationStep.Offered => "offer",
            RegistrationStep.AskingName => "name",
            RegistrationStep.ConfirmingName => "confirm_name",
            RegistrationStep.Reading => "sentence",
            RegistrationStep.ExtraSentence => "extra_sentence",
            _ => "saving",
        },
        _registration.Name, _registration.CurrentSentence,
        _registration.Step == RegistrationStep.Reading ? _registration.SentenceIndex + 1 : null);

    private void SyncRegistration()
    {
        RegistrationName = _registration.Name ?? "";
        RegistrationSentence = _registration.CurrentSentence ?? "";
        RegistrationState = _registration.Step;
        OnPropertyChanged(nameof(RegistrationCounter));
        OnPropertyChanged(nameof(RegistrationTitle));
        OnPropertyChanged(nameof(RegistrationIsNameQuestion));
        OnPropertyChanged(nameof(RegistrationShowsLater));
        OnPropertyChanged(nameof(RegistrationCanCancel));
    }

    // ---- The banner's buttons (and the same replies, said aloud, take the same road) ------------------------------

    [RelayCommand]
    private Task AcceptRegistration() => ReplyRegistrationAsync(RegistrationReply.Yes);

    [RelayCommand]
    private Task DeclineRegistration() => ReplyRegistrationAsync(RegistrationReply.No);

    [RelayCommand]
    private Task NeverRegistration() => ReplyRegistrationAsync(RegistrationReply.Never);

    [RelayCommand]
    private Task CancelRegistration() => ReplyRegistrationAsync(RegistrationReply.Cancel);

    private async Task ReplyRegistrationAsync(RegistrationReply reply)
    {
        await _registrationGate.WaitAsync();
        try
        {
            if (!_registration.IsOpen) return;
            var turn = reply == RegistrationReply.Cancel ? _registration.Cancel() : _registration.Reply(reply);
            if (turn == new RegistrationTurn()) return;
            await ApplyRegistrationTurnAsync(turn);
        }
        finally
        {
            _registrationGate.Release();
        }
    }

    // ---- The offer --------------------------------------------------------------------------------------------------

    private bool AskNameMode => NewVoiceModes.ToMode(NewVoiceMode) == RegistrationMode.AskName;

    /// <summary>After an answer to a voice question: whether a person the app does not know has just spoken, so a profile is
    /// offered (when recognition and the option are on): once per session with the sentences, once per new voice when the
    /// name is asked right away.</summary>
    private bool ShouldOfferRegistration(SpeakerResult? speaker, double audioMs, bool voiceQuestion) =>
        voiceQuestion && OfferProfiles && RecognizeSpeakers
        && (AskNameMode ? !WasAsked(speaker?.Embedding) : !_registrationOffered)
        && !_registration.IsOpen && !_onboarding.IsOpen && !IsEnrolling && _speakers.Available
        && (speaker is { Known: false, Score: not null, Skipped: null, Error: null }
            || (speaker is null && !_speakers.HasProfiles && audioMs >= Settings.SpeakerMinAudioMs));

    /// <summary>Whether this voice was already asked in this session without getting a profile.</summary>
    private bool WasAsked(float[]? print) =>
        print is not null && _askedVoices.Any(v => VectorMath.Cosine(v, print) >= _speakers.Threshold);

    /// <summary>Waits for the answer to be said, then makes the offer (or asks the name), unless another question came
    /// meanwhile. <paramref name="speaker"/> and <paramref name="questionWav"/>: the question that started it, whose voice
    /// print the name is asked for.</summary>
    private async Task OfferRegistrationWhenQuietAsync(string answerId, SpeakerResult? speaker, byte[]? questionWav)
    {
        SpeakerEmbedding? reference = null;
        if (AskNameMode)
        {
            reference = speaker?.Embedding is { } v ? new SpeakerEmbedding(v, speaker.SpeechMs)
                : questionWav is null ? null : await Task.Run(() => _speakers.Embed(questionWav));
            if (reference is null) return; // nothing to know the voice by
        }
        await Task.Delay(300);
        var until = _time.GetTimestamp() + 90 * _time.TimestampFrequency;
        while (_speech.IsSpeaking && _time.GetTimestamp() < until) await Task.Delay(200);
        await _dispatcher.InvokeAsync(async () =>
        {
            var askName = reference is not null && AskNameMode;
            if ((askName ? WasAsked(reference!.Vector) : _registrationOffered) || _registration.IsOpen || IsEnrolling || IsProcessing || IsRecording
                || VadState == VadState.Speech || _currentMessageId != answerId || !OfferProfiles) return;
            await _registrationGate.WaitAsync();
            try
            {
                RegistrationTurn turn;
                _registrationPrints.Clear();
                if (askName)
                {
                    _registrationRef = reference!.Vector;
                    _registrationPrints.Add(reference);
                    turn = _registration.AskName();
                }
                else
                {
                    _registrationOffered = true;
                    _registrationRef = null;
                    turn = _registration.Offer();
                }
                var mode = askName ? NewVoiceModes.AskName : NewVoiceModes.Sentences;
                AppLog.Write($"registration: offered ({mode})");
                Report("registration_offered", new { line = turn.Say, mode });
                await ApplyRegistrationTurnAsync(turn);
            }
            finally
            {
                _registrationGate.Release();
            }
        }).Task.Unwrap();
    }

    // ---- A recording or a text question while the registration is open -------------------------------------------

    /// <summary>The next question is the person's reply. Returns whether it was taken (false: it was an ordinary question,
    /// which goes on to be answered; its transcript, if one was made, is given back so it is not made twice).</summary>
    private async Task<(bool Taken, Task<CompletionResult>? Transcript)> HandleRegistrationInputAsync(
        List<float[]>? frames, int sampleRate, string? textQuestion, ControlQuestion? control, Task<CompletionResult>? transcript)
    {
        await _registrationGate.WaitAsync();
        try
        {
            if (!_registration.IsOpen) return (false, transcript);
            var step = _registration.Step;
            if (step == RegistrationStep.Enrolling) return (true, transcript);

            RegistrationTurn turn;
            string? heard = textQuestion;
            if (step == RegistrationStep.Reading)
            {
                if (frames is null)
                {
                    control?.Done.TrySetResult(new QuestionResult
                    {
                        Id = control.Id, Status = "registration", Question = textQuestion,
                        Error = "This step needs the voice reading the sentence: send audio, not text.",
                    });
                    return (true, transcript);
                }
                var wav = await Task.Run(() => WavEncoder.Encode16BitMono(Resampler.To16kMono(frames, sampleRate), Resampler.ModelSampleRate));
                var speechMs = SpeakerAudio.Prepare(wav).SpeechMs;
                var enough = speechMs >= SpeakerIdentifier.EnrollmentMinSpeechMs;
                if (enough) _registrationWavs.Add(wav);
                AppLog.Write($"registration: sentence {_registration.SentenceIndex + 1} {(enough ? "ok" : "too short")} ({speechMs / 1000:0.0} s of speech)");
                turn = _registration.RecordingChecked(enough);
            }
            else
            {
                // « Demander le prénom »: what the person says is also kept for their voice print, when it is their voice.
                if (_registration.Mode == RegistrationMode.AskName && frames is not null) await KeepRegistrationPrintAsync(frames, sampleRate);
                if (heard is null)
                {
                    transcript ??= StartTranscript(frames!, sampleRate);
                    try
                    {
                        heard = (await transcript.ConfigureAwait(true)).Text.Trim();
                    }
                    catch (Exception e) when (e is ModelException or HttpRequestException or OperationCanceledException)
                    {
                        AppLog.Write($"registration: transcription failed: {e.Message}");
                        heard = "";
                    }
                }
                heard = heard.Trim();
                if (heard.Length == 0)
                {
                    // Nothing was made out (noise, a breath): wait for the real reply.
                    control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "empty" });
                    return (true, transcript);
                }
                AppLog.Write($"registration: heard \"{heard}\" at step {step}");
                var quick = RegistrationReplies.Quick(heard);
                if (quick == RegistrationReply.Cancel) turn = _registration.Cancel();
                else if (step == RegistrationStep.ExtraSentence) turn = _registration.ExtraChecked(EnoughRegistrationSpeech());
                else if (step == RegistrationStep.AskingName && _registration.Mode == RegistrationMode.AskName && quick is RegistrationReply.No or RegistrationReply.Never)
                    turn = _registration.Reply(quick.Value);
                else if (step == RegistrationStep.AskingName)
                    turn = _registration.HearName(await _pipeline.ExtractFirstNameAsync(heard, CancellationToken.None));
                else
                    turn = _registration.Reply(await _pipeline.ClassifyRegistrationReplyAsync(heard, CancellationToken.None), EnoughRegistrationSpeech());
            }
            await ApplyRegistrationTurnAsync(turn);
            if (turn.Ended == RegistrationOutcome.Question) return (false, transcript); // an ordinary question after all
            control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "registration", Question = heard, Answer = turn.Say });
            return (true, transcript);
        }
        finally
        {
            _registrationGate.Release();
        }
    }

    /// <summary>Keeps the voice print of a reply when it holds enough speech and is the voice that started the flow (someone
    /// answering for the person is left out).</summary>
    private async Task KeepRegistrationPrintAsync(List<float[]> frames, int sampleRate)
    {
        if (_registrationRef is not { } reference) return;
        var print = await Task.Run(() => _speakers.Embed(WavEncoder.Encode16BitMono(Resampler.To16kMono(frames, sampleRate), Resampler.ModelSampleRate)));
        if (print is null)
        {
            AppLog.Write("registration: reply too short for the voice print");
            return;
        }
        var score = VectorMath.Cosine(reference, print.Vector);
        var same = score >= _speakers.Threshold;
        if (same) _registrationPrints.Add(print);
        AppLog.Write($"registration: reply {(same ? "kept" : "not the same voice")} for the voice print (score={score:0.000}, {print.SpeechMs / 1000:0.0} s; {RegistrationSpeechMs() / 1000:0.0} s in all)");
    }

    private double RegistrationSpeechMs() => _registrationPrints.Sum(p => p.SpeechMs);

    private bool EnoughRegistrationSpeech() => RegistrationSpeechMs() >= SpeakerIdentifier.ConversationMinSpeechMs;

    /// <summary>A recognised person whose profile was made from the conversation: their print learns from this clear
    /// recognition, in the background.</summary>
    private void RefineSpeakerInBackground(SpeakerResult result)
    {
        if (!_speakers.ShouldRefine(result)) return;
        _ = Task.Run(() =>
        {
            try
            {
                if (_speakers.Refine(result) is { } refined) AppLog.Write($"speaker: print of {refined.Name} refined ({refined.Samples} recordings)");
            }
            catch (Exception e)
            {
                AppLog.Write($"speaker: refining the print failed: {e.Message}");
            }
        });
    }

    // ---- Turns ------------------------------------------------------------------------------------------------------

    /// <summary>Shows and says what the state machine decided; saves the voice when the three sentences are in.</summary>
    private async Task ApplyRegistrationTurnAsync(RegistrationTurn turn)
    {
        SyncRegistration();
        if (turn.Say is { } say) SayLine(say);
        if (turn.Enroll)
        {
            // The three sentences are in: the voice is saved, and what comes next (greeted by name, or back to the name) is said.
            turn = await EnrollRegisteredVoiceAsync();
            SyncRegistration();
            if (turn.Say is { } after) SayLine(after);
        }
        if (turn.Ended is { } outcome)
        {
            var created = outcome == RegistrationOutcome.Created ? _registrationCreated : null;
            var askName = _registration.Mode == RegistrationMode.AskName;
            FinishRegistration(outcome);
            if (created is not null && askName)
            {
                // Met in the middle of a conversation: the onboarding waits, and is offered from the next session.
                ChangeSettingsOf(created.Id, s => s with { Onboarding = (s.Onboarding ?? new()) with { State = OnboardingProgress.Paused } });
                _onboardingOffered.Add(created.Id);
                AppLog.Write($"registration: onboarding of {created.Name} put off to a later session");
            }
            // The new person is met right after their voice is saved.
            else if (created is not null) await StartOnboardingForNewProfileAsync(created.Id);
            return;
        }
        if (!_registration.IsOpen) return;
        var info = ControlRegistrationInfo;
        Report("registration_step", new { step = info?.Step, name = _registration.Name, sentence = _registration.CurrentSentence, number = info?.SentenceNumber });
        ArmRegistrationTimer();
    }

    /// <summary>Saves the voice from the recorded sentences. Returns the state machine's next turn: the person is greeted by
    /// name, or a refusal at this last moment (the name was taken, say) sends them back to the name.</summary>
    private async Task<RegistrationTurn> EnrollRegisteredVoiceAsync()
    {
        var name = _registration.Name!;
        var wavs = _registrationWavs.ToList();
        if (_registration.Mode == RegistrationMode.AskName)
        {
            var prints = _registrationPrints.ToList();
            try
            {
                var profile = await Task.Run(() => _speakers.EnrollFrom(name, prints));
                AppLog.Write($"registration: voice print of {profile.Name} made from {prints.Count} recordings ({prints.Sum(p => p.SpeechMs) / 1000:0.0} s of speech)");
                AddEnrolledVoice(profile, "conversation");
                _registrationCreated = profile;
                return _registration.Enrolled();
            }
            catch (SpeakerProfileException e)
            {
                return _registration.EnrollFailed(e.Message);
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                AppLog.Write($"registration: saving failed: {e.Message}");
                return _registration.EnrollFailed(string.Format(Strings.Main_ImpossibleDEnregistrerLaVoix, e.Message));
            }
        }
        try
        {
            var result = await Task.Run(() => _speakers.Enroll(name, wavs));
            if (result.TooShort.Count > 0 || result.Profile is null)
            {
                _registrationWavs.Clear();
                return _registration.EnrollFailed(Strings.Registration_UnEnregistrementEtaitTropCourt);
            }
            AddEnrolledVoice(result.Profile, "spoken");
            _registrationCreated = result.Profile;
            return _registration.Enrolled();
        }
        catch (SpeakerProfileException e)
        {
            _registrationWavs.Clear();
            return _registration.EnrollFailed(e.Message);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write($"registration: saving failed: {e.Message}");
            _registrationWavs.Clear();
            return _registration.EnrollFailed(string.Format(Strings.Main_ImpossibleDEnregistrerLaVoix, e.Message));
        }
    }

    private SpeakerProfile? _registrationCreated;

    private void FinishRegistration(RegistrationOutcome outcome)
    {
        _registrationTimer?.Stop();
        _registrationWavs.Clear();
        var created = outcome == RegistrationOutcome.Created ? _registrationCreated : null;
        _registrationCreated = null;
        // « Demander le prénom »: a voice that did not get a profile is not asked again in this session.
        if (_registration.Mode == RegistrationMode.AskName && created is null && _registrationRef is { } asked) _askedVoices.Add(asked);
        _registrationRef = null;
        _registrationPrints.Clear();
        SyncRegistration();
        var outcomeName = outcome == RegistrationOutcome.NotEnoughSpeech ? "not_enough_speech" : outcome.ToString().ToLowerInvariant();
        AppLog.Write($"registration: ended ({outcomeName})");
        Report("registration_ended", new { outcome = outcomeName, id = created?.Id, name = created?.Name });
        if (outcome == RegistrationOutcome.Never) OfferProfiles = false;
        if (created is not null)
        {
            // The new person is the one talking: their settings come into force and the next answer greets them by name.
            ApplyProfile(created.Id, "voice");
            _previousSpeakerId = null;
        }
    }

    private void ArmRegistrationTimer()
    {
        _registrationTimer ??= new DispatcherTimer();
        _registrationTimer.Stop();
        _registrationTimer.Interval = _registration.IsAwaitingFirstReply ? OfferWait : StepWait;
        _registrationTimer.Tick -= OnRegistrationTimeout;
        _registrationTimer.Tick += OnRegistrationTimeout;
        _registrationTimer.Start();
    }

    private async void OnRegistrationTimeout(object? sender, EventArgs e)
    {
        _registrationTimer?.Stop();
        await _registrationGate.WaitAsync();
        try
        {
            if (!_registration.IsOpen || _registration.Step == RegistrationStep.Enrolling) return;
            await ApplyRegistrationTurnAsync(_registration.TimedOut());
        }
        finally
        {
            _registrationGate.Release();
        }
    }

    /// <summary>The assistant says a line outside any answer, in the active voice, and the banner shows it.</summary>
    private void SayLine(string text)
    {
        RegistrationSaid = text;
        SpeakLine(text);
    }

    /// <summary>The assistant says a line outside any answer, in the active voice (nothing when reading aloud is off).</summary>
    private void SpeakLine(string text, string? voice = null)
    {
        if (!SpeakAnswers) return;
        var msg = new SpeechMessage($"{DateTime.UtcNow.Ticks:x}-{Random.Shared.Next(0x10000):x4}", _time.GetTimestamp());
        _currentMessageId = msg.Id;
        _speech.BeginMessage(msg);
        // A voice sample is said in that voice, not in the active one.
        _speech.Enqueue(text, msg, voice is null ? null : VoiceList.ResolveVoice(_voiceList, voice, Settings));
    }

    /// <summary>A new voice was saved (by the window, by an agent or by the spoken registration): it starts with a copy of
    /// the settings in force and shows in the list.</summary>
    private void AddEnrolledVoice(SpeakerProfile profile, string how)
    {
        AppLog.Write($"voice profile added ({how}): {profile.Name}");
        StartProfileSettings(profile.Id);
        RefreshSpeakerProfiles();
        Report("speakers_changed");
    }

    // ---- Welcome when a voice is recognised ---------------------------------------------------------------------

    /// <summary>The person welcomed last (until another person speaks or the app restarts).</summary>
    private string? _welcomedSpeakerId;
    private string? _lastWelcome;

    /// <summary>A recognised person who was not welcomed yet: the assistant says a welcome with their name before the answer
    /// (its first chunk, in their voice), and the window shows it.</summary>
    private void WelcomeSpeaker(string id, string name, SpeechMessage? answer)
    {
        _welcomedSpeakerId = id;
        var phrase = Core.Text.Welcome.Pick(_time.GetLocalNow().DateTime, name, _lastWelcome, PersonaOf(id).Assistant.Name, Settings.WelcomeText);
        _lastWelcome = phrase;
        AppLog.Write($"welcome: \"{phrase}\"");
        Report("welcomed", new { id, name, phrase });
        ShowNotice(phrase, sticky: false);
        if (answer is not null) _speech.Enqueue(phrase, answer);
    }

    // ---- Greeting at launch -------------------------------------------------------------------------------------------

    /// <summary>The app started again by itself (« Redémarrer »): no greeting.</summary>
    public bool LaunchedByRestart { get; set; }

    /// <summary>Says the introduction once the voice is ready. <paramref name="voiceReady"/>: the warm-up reached the voice.</summary>
    private void GreetAtStartup(bool voiceReady)
    {
        string? skipped = !StartupGreeting ? "option_off" : LaunchedByRestart ? "restart" : !voiceReady || !SpeakAnswers ? "speech_unavailable" : null;
        if (skipped is not null)
        {
            AppLog.Write($"greeting: skipped ({skipped})");
            Report("greeted", new { phrase = (string?)null, skipped });
            return;
        }
        var phrase = GreetingPhrases.Pick(_time.GetLocalNow().DateTime, _lastGreeting, ComputerIdentity().Name, Settings.StartupGreetingText);
        _lastGreeting = phrase;
        QueueSave();
        AppLog.Write($"greeting: \"{phrase}\"");
        Report("greeted", new { phrase, skipped = (string?)null });
        SayLine(phrase);
    }

}
