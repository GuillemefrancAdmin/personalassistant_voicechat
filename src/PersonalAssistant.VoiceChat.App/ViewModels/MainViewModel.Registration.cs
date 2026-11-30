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
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Text;
using PersonalAssistant.VoiceChat.Core.Tts;
using GreetingPhrases = PersonalAssistant.VoiceChat.Core.Text.StartupGreeting;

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

    /// <summary>How long the offer waits for a reply, and each later step.</summary>
    private static readonly TimeSpan OfferWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StepWait = TimeSpan.FromSeconds(120);

    private void InitRegistration() =>
        _registration = new VoiceRegistration(EnrollSentences, name => EnrollNameProblem(name));

    // ---- What the window shows ------------------------------------------------------------------------------------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(RegistrationOpen), nameof(RegistrationCanCancel), nameof(RegistrationIsOffer), nameof(RegistrationIsConfirm),
        nameof(RegistrationIsReading), nameof(RegistrationTitle), nameof(RegistrationCounter))]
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
    public bool RegistrationCanCancel => RegistrationOpen && !RegistrationIsOffer;
    public bool RegistrationIsOffer => RegistrationState == RegistrationStep.Offered;
    public bool RegistrationIsConfirm => RegistrationState == RegistrationStep.ConfirmingName;
    public bool RegistrationIsReading => RegistrationState is RegistrationStep.Reading or RegistrationStep.Enrolling;
    public string RegistrationCounter => $"{Math.Min(_registration.SentenceIndex + 1, EnrollSentences.Count)}/{EnrollSentences.Count}";

    public string RegistrationTitle => RegistrationState switch
    {
        RegistrationStep.Offered => "Créer un profil pour ta voix ?",
        RegistrationStep.AskingName => "Dis-moi ton prénom.",
        RegistrationStep.ConfirmingName => $"Je t'appelle {RegistrationName}, c'est bien ça ?",
        RegistrationStep.Reading => $"{RegistrationName} : lis la phrase {RegistrationCounter}.",
        RegistrationStep.Enrolling => $"{RegistrationName} : je retiens ta voix…",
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

    /// <summary>After an answer to a voice question: whether a person the app does not know has just spoken, so a profile is
    /// offered (once per session, when recognition and the option are on).</summary>
    private bool ShouldOfferRegistration(SpeakerResult? speaker, double audioMs, bool voiceQuestion) =>
        voiceQuestion && OfferProfiles && RecognizeSpeakers && !_registrationOffered
        && !_registration.IsOpen && !_onboarding.IsOpen && !IsEnrolling && _speakers.Available
        && (speaker is { Known: false, Score: not null, Skipped: null, Error: null }
            || (speaker is null && !_speakers.HasProfiles && audioMs >= Settings.SpeakerMinAudioMs));

    /// <summary>Waits for the answer to be said, then makes the offer, unless another question came meanwhile.</summary>
    private async Task OfferRegistrationWhenQuietAsync(string answerId)
    {
        await Task.Delay(300);
        var until = _time.GetTimestamp() + 90 * _time.TimestampFrequency;
        while (_speech.IsSpeaking && _time.GetTimestamp() < until) await Task.Delay(200);
        await _dispatcher.InvokeAsync(async () =>
        {
            if (_registrationOffered || _registration.IsOpen || IsEnrolling || IsProcessing || IsRecording
                || VadState == VadState.Speech || _currentMessageId != answerId || !OfferProfiles) return;
            await _registrationGate.WaitAsync();
            try
            {
                _registrationOffered = true;
                var turn = _registration.Offer();
                AppLog.Write("registration: offered");
                Report("registration_offered", new { line = turn.Say });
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
                if (RegistrationReplies.Quick(heard) == RegistrationReply.Cancel) turn = _registration.Cancel();
                else if (step == RegistrationStep.AskingName)
                    turn = _registration.HearName(await _pipeline.ExtractFirstNameAsync(heard, CancellationToken.None));
                else
                    turn = _registration.Reply(await _pipeline.ClassifyRegistrationReplyAsync(heard, CancellationToken.None));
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
            FinishRegistration(outcome);
            // The new person is met right after their voice is saved.
            if (created is not null) await StartOnboardingForNewProfileAsync(created.Id);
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
        try
        {
            var result = await Task.Run(() => _speakers.Enroll(name, wavs));
            if (result.TooShort.Count > 0 || result.Profile is null)
            {
                _registrationWavs.Clear();
                return _registration.EnrollFailed("Un enregistrement était trop court.");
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
            return _registration.EnrollFailed($"Impossible d'enregistrer la voix : {e.Message}");
        }
    }

    private SpeakerProfile? _registrationCreated;

    private void FinishRegistration(RegistrationOutcome outcome)
    {
        _registrationTimer?.Stop();
        _registrationWavs.Clear();
        var created = outcome == RegistrationOutcome.Created ? _registrationCreated : null;
        _registrationCreated = null;
        SyncRegistration();
        AppLog.Write($"registration: ended ({outcome.ToString().ToLowerInvariant()})");
        Report("registration_ended", new { outcome = outcome.ToString().ToLowerInvariant(), id = created?.Id, name = created?.Name });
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
        _registrationTimer.Interval = _registration.Step == RegistrationStep.Offered ? OfferWait : StepWait;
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
        var phrase = Core.Text.Welcome.Pick(DateTime.Now, name, _lastWelcome, PersonaOf(id).Assistant.Name, Settings.WelcomeText);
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
        var phrase = GreetingPhrases.Pick(DateTime.Now, _lastGreeting, ComputerIdentity().Name, Settings.StartupGreetingText);
        _lastGreeting = phrase;
        QueueSave();
        AppLog.Write($"greeting: \"{phrase}\"");
        Report("greeted", new { phrase, skipped = (string?)null });
        SayLine(phrase);
    }

}
