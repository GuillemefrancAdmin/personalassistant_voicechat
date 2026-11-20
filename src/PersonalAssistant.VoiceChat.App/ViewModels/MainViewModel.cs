using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Presentation;
using PersonalAssistant.VoiceChat.Core.Search;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Text;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

public enum VadState { Off, Listening, Speech }

/// <summary>A voice in the Voix list (Group: "Profils Voice Studio", "Alias OpenAI", or "" for
/// the current voice when it is not in the list).</summary>
public sealed record VoiceOption(string Id, string Display, string Group);

/// <summary>A Découpage choice.</summary>
public sealed record ChunkingOption(string Id, string Label, string Help);

/// <summary>Application state and behaviour (port of the web UI's main component).</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public const int LiveIntervalMs = 5000;

    private readonly Dispatcher _dispatcher;
    private readonly AnswerPipeline _pipeline;
    private readonly ModelWarmUp _warmUp;
    private readonly VoiceStudioClient _voiceStudio;
    private readonly SpeechQueue _speech;
    private readonly PlaybackEngine _playback;
    private readonly MicrophoneCapture _mic = new();
    private readonly string _preferencesPath;
    private readonly TimeProvider _time = TimeProvider.System;
    private readonly Dictionary<string, MessageStatsViewModel> _statsById = [];
    private readonly DispatcherTimer _durationTimer;
    private readonly DispatcherTimer _liveTimer;
    private readonly DispatcherTimer _saveTimer;

    // Push-to-record state.
    private readonly object _framesLock = new();
    private List<float[]> _frames = [];
    private bool _cancelRecording;
    private long _stopTimestamp;
    private CancellationTokenSource? _liveCts;
    private bool _liveInFlight;

    // Hands-free state (the detector runs on the capture thread).
    private VoiceActivityDetector? _vad;
    private volatile bool _speakingForVad;

    // Voices from Voice Studio (null until loaded), filtered by VOICE_STUDIO_VOICES.
    private VoiceList? _voiceList;

    // The search Gemma proposed in the last answer: the next recording is the user's reply.
    private PendingSearch? _pendingSearch;

    // Speaker recognition: who spoke in the last completed answer (greeting only when it changes), and
    // the voice enrolment in progress.
    private readonly SpeakerIdentifier _speakers;
    private string? _previousSpeakerId;
    private readonly List<byte[]> _enrollWavs = [];
    private bool _resumeListeningAfterEnroll;
    private bool _speakersLoaded;

    // Current answer.
    private CancellationTokenSource? _answerCts;
    private string? _currentMessageId;

    // Coalesced streaming text updates (at most one per rendered frame).
    private string _pendingStreamingText = "";
    private bool _streamingUpdateQueued;

    /// <param name="appDirectory">Where a relative <c>SPEAKER_MODEL</c> starts (the folder holding <c>.env</c>);
    /// the application folder when null.</param>
    public MainViewModel(AppSettings settings, HttpClient llmHttp, HttpClient voiceHttp, string preferencesPath,
        string? appDirectory = null)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        Settings = settings;
        _preferencesPath = preferencesPath;
        var llm = new LiteLlmClient(llmHttp, settings.LiteLlmBaseUrl, settings.LiteLlmApiKey);
        var search = settings.WebSearchConfigured
            ? new WebSearchClient(llmHttp, settings.LiteLlmBaseUrl, settings.LiteLlmApiKey, settings.WebSearchTool, settings.WebSearchMaxResults)
            : null;
        // The model and the profile file load in the background warm-up, never on the UI thread.
        _speakers = SpeakerRecognition.Create(settings, appDirectory ?? AppContext.BaseDirectory);
        _pipeline = new AnswerPipeline(llm, settings, searchClient: search, speakers: _speakers);
        _voiceStudio = new VoiceStudioClient(voiceHttp, settings);
        _warmUp = new ModelWarmUp(llm, settings, _voiceStudio, search, _speakers);
        _playback = new PlaybackEngine();
        _speech = new SpeechQueue(_voiceStudio, _playback, SynthesisVoice);
        _speech.SpeakingChanged += s => { _speakingForVad = s; Post(() => IsSpeaking = s); };
        _speech.Error += e => Post(() => Error = e);
        _speech.StatsChanged += (id, tts) => Post(() => StatsFor(id).Update(m => m with { Tts = tts }));
        _playback.Failed += e => Post(() => Error = e);
        _mic.FrameAvailable += OnMicFrame;
        _mic.Failed += e => Post(() => OnMicFailed(e));

        var prefs = UserPreferences.Load(preferencesPath);
        Voice = prefs.Voice ?? "";
        TtsChunkingId = prefs.Chunking;
        Expressive = prefs.Expressive;
        Relay = prefs.Relay;
        WebSearch = prefs.WebSearch;
        ConversationEnabled = prefs.Conversation;
        RecognizeSpeakers = prefs.RecognizeSpeakers;
        HandsFree = prefs.HandsFree;
        LiveEnabled = prefs.LiveEnabled;
        SettingsErrors = string.Join(Environment.NewLine, settings.Validate());

        _durationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _durationTimer.Tick += (_, _) => Duration++;
        _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LiveIntervalMs) };
        _liveTimer.Tick += async (_, _) => await SendLiveChunkAsync();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => SavePreferences();
        _initialized = true;
    }

    private readonly bool _initialized;

    public AppSettings Settings { get; }
    public MicrophoneCapture Microphone => _mic;
    /// <summary>History list, newest first: <see cref="ExchangeViewModel"/> entries and
    /// <see cref="ConversationSeparator"/> lines.</summary>
    public ObservableCollection<object> Exchanges { get; } = [];
    public int ExchangeCount => Exchanges.OfType<ExchangeViewModel>().Count();
    private readonly Conversation _conversation = new();
    public ObservableCollection<VoiceOption> Voices { get; } = [];
    public IReadOnlyList<ChunkingOption> ChunkingOptions { get; } = [.. TtsChunking.All.Select(c => new ChunkingOption(c.Id, c.Label, c.Help))];

    // ---- Observable state ---------------------------------------------------------------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsAnswerMode), nameof(IsTranscribeMode), nameof(StatusText), nameof(ShowSpeakOptions), nameof(ShowWebSearchOption))]
    public partial PipelineMode Mode { get; set; } = PipelineMode.Transcribe;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SomethingToStop), nameof(StatusText), nameof(ModeEnabled), nameof(RecordButtonLabel), nameof(RecordButtonActive), nameof(RecordButtonTooltip), nameof(WaveformActive))]
    public partial bool IsRecording { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SomethingToStop), nameof(StatusText), nameof(ModeEnabled), nameof(RecordButtonEnabled), nameof(ShowStreaming))]
    public partial bool IsProcessing { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SomethingToStop))]
    public partial bool IsSpeaking { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowLivePreview))]
    public partial string LiveText { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStreaming))]
    public partial string StreamingText { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStreaming), nameof(HasStreamingQuestion))]
    public partial string StreamingQuestion { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial string SettingsErrors { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SettingsToggleLabel))]
    public partial bool ShowSettings { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(DurationText))]
    public partial int Duration { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool LiveEnabled { get; set; } = true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowSpeakOptions))]
    public partial bool SpeakAnswers { get; set; } = true;

    [ObservableProperty]
    public partial bool Expressive { get; set; } = true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowWebSearchOption))]
    public partial bool Relay { get; set; } = true;

    /// <summary>"Recherche web": Gemma may propose a web search in relay mode.</summary>
    [ObservableProperty]
    public partial bool WebSearch { get; set; } = true;

    /// <summary>"Conversation": Répondre answers keep the earlier turns of the session.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanStartNewConversation))]
    public partial bool ConversationEnabled { get; set; }

    public bool CanStartNewConversation => ConversationEnabled && _conversation.Count > 0;

    /// <summary>"Reconnaître les voix": a recognised speaker is called by name (Répondre mode).</summary>
    [ObservableProperty]
    public partial bool RecognizeSpeakers { get; set; } = true;

    /// <summary>The recognised voices ("Voix reconnues" in the settings).</summary>
    public ObservableCollection<SpeakerProfileViewModel> SpeakerProfiles { get; } = [];

    /// <summary>Why recognition can't be used (model missing…), or empty.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasSpeakerStatus))]
    public partial string SpeakerStatus { get; set; } = "";

    public bool HasSpeakerStatus => SpeakerStatus.Length > 0;

    // Voice enrolment: first name, then three sentences read aloud.
    [ObservableProperty, NotifyPropertyChangedFor(nameof(EnrollCounter), nameof(EnrollSentence), nameof(EnrollCanRecord), nameof(EnrollRecordLabel))]
    public partial bool IsEnrolling { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(EnrollCanRecord))]
    public partial string EnrollName { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(EnrollCounter), nameof(EnrollSentence))]
    public partial int EnrollStep { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasEnrollMessage))]
    public partial string EnrollMessage { get; set; } = "";

    /// <summary>The recording is being checked and turned into a voice print.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(EnrollCanRecord))]
    public partial bool EnrollBusy { get; set; }

    public static readonly IReadOnlyList<string> EnrollSentences =
    [
        "Le petit chat gris saute sur la table de la cuisine.",
        "Quelle heure est-il à Montréal en ce moment ?",
        "J'aimerais écouter de la musique douce ce soir.",
    ];

    public string EnrollSentence => EnrollSentences[Math.Min(EnrollStep, EnrollSentences.Count - 1)];
    public string EnrollCounter => $"{Math.Min(EnrollStep + 1, EnrollSentences.Count)}/{EnrollSentences.Count}";
    public bool HasEnrollMessage => EnrollMessage.Length > 0;
    public bool EnrollCanRecord => IsEnrolling && !EnrollBusy && (IsRecording || EnrollName.Trim().Length > 0);
    public string EnrollRecordLabel => IsRecording ? "Arrêter" : "Enregistrer";

    [ObservableProperty]
    public partial SearchLines StreamingSearches { get; set; } = SearchLines.Empty;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(RecordButtonLabel), nameof(RecordButtonEnabled), nameof(RecordButtonTooltip))]
    public partial bool HandsFree { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SomethingToStop), nameof(RecordButtonLabel), nameof(RecordButtonActive), nameof(RecordButtonTooltip))]
    public partial bool Listening { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(WaveformActive), nameof(IsSpeechDetected))]
    public partial VadState VadState { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ChunkingHelp))]
    public partial string TtsChunkingId { get; set; } = TtsChunking.Sentences;

    [ObservableProperty]
    public partial string Voice { get; set; } = "";

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasVoicesError), nameof(VoicesEnabled))]
    public partial string? VoicesError { get; set; }

    // ---- Derived state ------------------------------------------------------------------

    public bool IsAnswerMode
    {
        get => Mode == PipelineMode.Answer;
        set { if (value) Mode = PipelineMode.Answer; }
    }

    public bool IsTranscribeMode
    {
        get => Mode == PipelineMode.Transcribe;
        set { if (value) Mode = PipelineMode.Transcribe; }
    }

    public bool ShowSpeakOptions => IsAnswerMode && SpeakAnswers;
    public bool ShowWebSearchOption => IsAnswerMode && Relay;
    /// <summary>Few voices (VOICE_STUDIO_VOICES): radio buttons instead of a list.</summary>
    public bool ShowVoiceRadios => Voices.Count is > 0 and <= MaxRadioVoices && Voices.All(v => v.Group.Length > 0);
    public const int MaxRadioVoices = 3;
    public bool ModeEnabled => !IsRecording && !IsProcessing;
    public bool SomethingToStop => IsSpeaking || IsProcessing || IsRecording || Listening;
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool HasSettingsErrors => !string.IsNullOrEmpty(SettingsErrors);
    public bool HasVoicesError => !string.IsNullOrEmpty(VoicesError);
    public bool VoicesEnabled => !(HasVoicesError && Voices.Count == 0);
    public bool ShowLivePreview => IsRecording && LiveText.Length > 0;
    public bool ShowStreaming => IsProcessing && (StreamingText.Length > 0 || StreamingQuestion.Length > 0);
    public bool HasStreamingQuestion => StreamingQuestion.Length > 0;
    public bool WaveformActive => IsRecording || VadState != VadState.Off;
    public bool IsSpeechDetected => VadState == VadState.Speech;
    public bool RecordButtonEnabled => !(IsProcessing && !HandsFree);
    public bool RecordButtonActive => IsRecording || Listening;
    public string RecordButtonLabel => IsRecording || Listening ? "Arrêter" : HandsFree ? "Écouter" : "Enregistrer";
    public string RecordButtonTooltip => HandsFree
        ? Listening ? "Arrêter l'écoute" : "Écouter : commencer l'écoute mains libres"
        : IsRecording ? "Arrêter et envoyer" : "Enregistrer";
    public string DurationText => $"{Duration / 60:00}:{Duration % 60:00}";
    public string SettingsToggleLabel => ShowSettings ? "▾ Hide Settings" : "▸ Server Settings";
    public string ChunkingHelp => TtsChunking.All.FirstOrDefault(c => c.Id == TtsChunkingId).Help ?? "";
    public string LiveLabel => $"Live transcription (every {LiveIntervalMs / 1000}s while recording)";

    public string StatusText =>
        VadState == VadState.Speech ? "Je t'écoute…"
        : IsProcessing ? "Transcribing with Gemma 4…"
        : IsRecording ? Mode == PipelineMode.Answer
            ? "Recording — tap to stop and get the answer"
            : LiveEnabled ? "Recording — live transcription active" : "Tap to stop"
        : VadState == VadState.Listening ? "Mains libres — parle quand tu veux"
        : HandsFree ? "Mains libres — appuie sur Écouter pour commencer l'écoute"
        : "Appuie sur Enregistrer, puis de nouveau pour envoyer";

    // Active configuration shown in the settings panel (never the keys).
    public string ConfigSummary =>
        $"LiteLLM : {Settings.LiteLlmBaseUrl}\nModèle : {Settings.LiteLlmModel}\n" +
        $"Modèle avancé (relais) : {(Settings.RelayAvailable ? Settings.ContinueModel : "désactivé")}\n" +
        $"Recherche web : {(Settings.WebSearchConfigured ? Settings.WebSearchTool : "désactivée (WEB_SEARCH_TOOL vide)")}\n" +
        $"Reconnaissance des voix : seuil {StatsPresenter.FormatScore(Settings.SpeakerThreshold)}, modèle {System.IO.Path.GetFileName(Settings.SpeakerModel)}\n" +
        $"Voice Studio : {Settings.VoiceStudioUrl}";

    // ---- Property change hooks ----------------------------------------------------------

    partial void OnModeChanged(PipelineMode value) => WarmUp();

    partial void OnSpeakAnswersChanged(bool value)
    {
        if (!value) _speech.Stop();
        WarmUp();
    }

    partial void OnVoiceChanged(string value)
    {
        QueueSave();
        WarmUp();
    }

    partial void OnTtsChunkingIdChanged(string value) => QueueSave();
    partial void OnExpressiveChanged(bool value) => QueueSave();
    partial void OnRelayChanged(bool value) => QueueSave();
    partial void OnWebSearchChanged(bool value) => QueueSave();

    partial void OnConversationEnabledChanged(bool value)
    {
        if (!value) EndConversation(); // turning it off ends the conversation
        QueueSave();
    }

    /// <summary>"Nouvelle conversation": the next question starts without context. The voice
    /// and any answer in progress go on; that answer is not added to the new conversation.</summary>
    [RelayCommand]
    private void NewConversation() => EndConversation();

    private void EndConversation()
    {
        if (_conversation.Count > 0) Exchanges.Insert(0, new ConversationSeparator());
        _conversation.Clear();
        _previousSpeakerId = null; // the next known speaker is greeted again
        OnPropertyChanged(nameof(CanStartNewConversation));
    }

    partial void OnRecognizeSpeakersChanged(bool value) => QueueSave();
    partial void OnLiveEnabledChanged(bool value) => QueueSave();

    partial void OnHandsFreeChanged(bool value)
    {
        if (!_initialized) return;
        if (value && IsRecording) StopRecording(); // sends what was recorded
        if (!value) Listening = false;
        QueueSave();
    }

    partial void OnListeningChanged(bool value)
    {
        if (value) StartListening();
        else StopListening();
    }

    // ---- Startup ------------------------------------------------------------------------

    public async Task InitializeAsync()
    {
        OnPropertyChanged(nameof(HasSettingsErrors));
        await LoadVoicesAsync();
        _ = WarmUpModelsAsync();
    }

    /// <summary>Loads every model in the background at startup (relay model, Gemma, web
    /// search, the allowed voices), so the first question doesn't pay the loading.</summary>
    private async Task WarmUpModelsAsync()
    {
        IReadOnlyList<string> voices = _voiceList?.AllowedIds is { } ids
            ? [.. _voiceList.Voices.Select(v => v.Id).Where(ids.Contains)]
            : [SynthesisVoice()];
        var t0 = Stopwatch.GetTimestamp();
        var steps = await Task.Run(() => _warmUp.RunAsync(voices));
        foreach (var s in steps)
            AppLog.Write($"warm-up: {s.Name} {(s.Ok ? "ok" : $"failed ({s.Error})")} in {s.ElapsedMs:0} ms");
        AppLog.Write($"warm-up: done in {Stopwatch.GetElapsedTime(t0).TotalSeconds:0.0} s");
        // The model and the profile file are loaded now: show the voices.
        _speakersLoaded = true;
        Post(RefreshSpeakerProfiles);
    }

    // ---- Voix reconnues -----------------------------------------------------------------

    private void RefreshSpeakerProfiles()
    {
        if (!_speakersLoaded) return;
        SpeakerStatus = _speakers.UnavailableReason is { } reason
            ? $"Reconnaissance des voix indisponible : {reason}"
            : _speakers.Store?.IgnoredReason is { } ignored ? $"Voix enregistrées inutilisables : {ignored}" : "";
        SpeakerProfiles.Clear();
        foreach (var p in _speakers.Store?.Profiles ?? [])
            SpeakerProfiles.Add(new SpeakerProfileViewModel(p.Id, p.Name, this));
    }

    /// <summary>"Ajouter une voix": first name, then three sentences. Hands-free listening is paused meanwhile.</summary>
    [RelayCommand]
    private void StartEnrollment()
    {
        if (IsEnrolling || IsRecording || IsProcessing) return;
        if (!_speakers.Available)
        {
            Error = _speakers.UnavailableReason ?? "La reconnaissance des voix n'est pas disponible.";
            return;
        }
        Error = null;
        _speech.Stop();
        _enrollWavs.Clear();
        EnrollName = "";
        EnrollStep = 0;
        EnrollMessage = "";
        _resumeListeningAfterEnroll = Listening;
        if (Listening) Listening = false;
        IsEnrolling = true;
    }

    [RelayCommand]
    private void CancelEnrollment()
    {
        if (!IsEnrolling) return;
        if (IsRecording)
        {
            _cancelRecording = true;
            StopRecording();
        }
        EndEnrollment();
    }

    private void EndEnrollment()
    {
        _enrollWavs.Clear();
        EnrollName = "";
        EnrollStep = 0;
        EnrollMessage = "";
        EnrollBusy = false;
        IsEnrolling = false;
        if (_resumeListeningAfterEnroll && HandsFree) Listening = true;
        _resumeListeningAfterEnroll = false;
    }

    /// <summary>Why the typed first name can't be used, or null.</summary>
    private string? EnrollNameProblem()
    {
        try
        {
            var clean = SpeakerProfileStore.CleanName(EnrollName);
            return _speakers.Store!.Profiles.Any(p => SpeakerProfileStore.NameKey(p.Name) == SpeakerProfileStore.NameKey(clean))
                ? $"Le prénom « {clean} » est déjà utilisé."
                : null;
        }
        catch (SpeakerProfileException e)
        {
            return e.Message;
        }
    }

    /// <summary>One enrolment recording: checked for enough speech, kept, and after the third the profile is made.</summary>
    private async Task HandleEnrollmentRecordingAsync(List<float[]> frames, int sampleRate)
    {
        EnrollBusy = true;
        try
        {
            var wav = await Task.Run(() =>
                WavEncoder.Encode16BitMono(Resampler.To16kMono(frames, sampleRate), Resampler.ModelSampleRate));
            var speechMs = SpeakerAudio.Prepare(wav).SpeechMs;
            if (speechMs < SpeakerIdentifier.EnrollmentMinSpeechMs)
            {
                EnrollMessage = $"Enregistrement trop court ({speechMs / 1000:0.0} s de voix, 2 s au minimum) : recommence cette phrase.";
                return;
            }
            _enrollWavs.Add(wav);
            EnrollMessage = "";
            EnrollStep = _enrollWavs.Count;
            if (_enrollWavs.Count < SpeakerIdentifier.EnrollmentRecordings) return;

            var recordings = _enrollWavs.ToList();
            var result = await Task.Run(() => _speakers.Enroll(EnrollName, recordings));
            if (result.TooShort.Count > 0)
            {
                // Not expected (each recording was checked), but nothing was saved: start the sentences over.
                _enrollWavs.Clear();
                EnrollStep = 0;
                EnrollMessage = "Un enregistrement était trop court : recommence les trois phrases.";
                return;
            }
            AppLog.Write($"voice profile added: {result.Profile!.Name}");
            RefreshSpeakerProfiles();
            EndEnrollment();
        }
        catch (SpeakerProfileException e)
        {
            // Name taken or invalid at the last moment: keep the recordings, let the user fix the name.
            _enrollWavs.RemoveAt(_enrollWavs.Count - 1);
            EnrollStep = _enrollWavs.Count;
            EnrollMessage = e.Message + " Corrige le prénom puis enregistre de nouveau la dernière phrase.";
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write($"voice enrolment failed: {e.Message}");
            EnrollMessage = $"Impossible d'enregistrer la voix : {e.Message}";
        }
        finally
        {
            EnrollBusy = false;
        }
    }

    internal void RenameSpeaker(SpeakerProfileViewModel profile, string name)
    {
        try
        {
            _speakers.Store!.Rename(profile.Id, name);
            Error = null;
        }
        catch (SpeakerProfileException e)
        {
            Error = e.Message;
        }
        RefreshSpeakerProfiles();
    }

    internal void DeleteSpeaker(SpeakerProfileViewModel profile)
    {
        var answer = System.Windows.MessageBox.Show(
            $"Supprimer la voix de « {profile.Name} » ? Son empreinte vocale sera effacée.",
            "Voix reconnues", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        if (answer != System.Windows.MessageBoxResult.Yes) return;
        try
        {
            _speakers.Store!.Delete(profile.Id);
            if (_previousSpeakerId == profile.Id) _previousSpeakerId = null;
            Error = null;
        }
        catch (SpeakerProfileException e)
        {
            Error = e.Message;
        }
        RefreshSpeakerProfiles();
    }

    [RelayCommand]
    private async Task LoadVoicesAsync()
    {
        VoicesError = null;
        try
        {
            var list = await _voiceStudio.ListVoicesAsync(CancellationToken.None);
            _voiceList = list;
            // A saved voice outside VOICE_STUDIO_VOICES falls back to the allowed default.
            if (string.IsNullOrEmpty(Voice) || !list.IsAllowed(Voice))
                Voice = list.Default.Length > 0 ? list.Default : "default";
            SetVoiceOptions(list.Voices);
        }
        catch (VoiceStudioException e)
        {
            VoicesError = $"Voix indisponibles : {e.Message}";
            if (string.IsNullOrEmpty(Voice)) Voice = Settings.VoiceStudioVoice;
            SetVoiceOptions([]);
        }
        OnPropertyChanged(nameof(VoicesEnabled));
    }

    private void SetVoiceOptions(IReadOnlyList<VoiceInfo> voices)
    {
        var current = Voice;
        Voices.Clear();
        if (!voices.Any(v => v.Id == current))
            Voices.Add(new VoiceOption(current, current, ""));
        foreach (var v in voices)
            Voices.Add(new VoiceOption(v.Id, v.Display, v.IsProfile ? "Profils Voice Studio" : "Alias OpenAI"));
        Voice = current; // keep the selection after the list was rebuilt
        OnPropertyChanged(nameof(Voice));
        OnPropertyChanged(nameof(ShowVoiceRadios));
    }

    private string? VoiceName(string? id) => Voices.FirstOrDefault(v => v.Id == id && v.Group.Length > 0)?.Display is { } d
        ? d.Split(" (")[0]
        : id;

    /// <summary>The voice Voice Studio is asked for: the chosen one when allowed.</summary>
    private string SynthesisVoice() => VoiceList.ResolveVoice(_voiceList, Voice, Settings);

    /// <summary>Loads the TTS model and voice before the first answer.</summary>
    private void WarmUp()
    {
        if (!_initialized || Mode != PipelineMode.Answer || !SpeakAnswers || string.IsNullOrEmpty(Voice)) return;
        _ = _speech.WarmUpAsync(SynthesisVoice());
    }

    // ---- Commands -----------------------------------------------------------------------

    [RelayCommand]
    private void ToggleSettings() => ShowSettings = !ShowSettings;

    [RelayCommand]
    private void ToggleLive() => LiveEnabled = !LiveEnabled;

    [RelayCommand]
    private void RecordButton()
    {
        if (IsEnrolling)
        {
            // Enrolment is always push-to-record, hands-free or not.
            if (IsRecording) StopRecording();
            else if (!EnrollBusy) StartEnrollmentRecording();
            return;
        }
        if (HandsFree) Listening = !Listening;
        else if (IsRecording) StopRecording();
        else StartRecording();
    }

    /// <summary>Arrêter / Escape: the voice goes quiet, the answer being generated is dropped,
    /// a recording in progress is discarded (not sent) and hands-free listening stops.</summary>
    [RelayCommand]
    private void StopAll()
    {
        StopVoice();
        if (IsRecording)
        {
            _cancelRecording = true;
            StopRecording();
        }
        if (_answerCts is not null)
        {
            _answerCts.Cancel();
            _answerCts = null;
            _currentMessageId = null;
            IsProcessing = false;
            SetStreamingText("");
            StreamingQuestion = "";
        }
        Listening = false;
    }

    private void StopVoice() => _speech.StopVoice(_currentMessageId);

    // ---- Push-to-record -----------------------------------------------------------------

    private void StartEnrollmentRecording()
    {
        if (EnrollNameProblem() is { } problem)
        {
            EnrollMessage = problem;
            return;
        }
        EnrollMessage = "";
        StartRecording();
    }

    private void StartRecording()
    {
        Error = null;
        LiveText = "";
        _speech.Stop();
        lock (_framesLock) _frames = [];
        try
        {
            _mic.Start();
            AppLog.Write($"record start: rate={_mic.SampleRate} comms={_mic.CommunicationsMode}");
        }
        catch (MicrophoneUnavailableException e)
        {
            AppLog.Write($"record start failed: {e.InnerException?.Message}");
            Error = e.Message;
            return;
        }
        _cancelRecording = false;
        Duration = 0;
        IsRecording = true;
        _durationTimer.Start();
        // Live preview in transcribe mode only: answering a half-finished question makes no sense.
        if (LiveEnabled && Mode == PipelineMode.Transcribe && !IsEnrolling) _liveTimer.Start();
    }

    private void StopRecording()
    {
        _stopTimestamp = _time.GetTimestamp();
        _durationTimer.Stop();
        _liveTimer.Stop();
        _liveCts?.Cancel();
        _liveInFlight = false;
        if (!Listening) _mic.Stop();
        IsRecording = false;
        List<float[]> frames;
        lock (_framesLock)
        {
            frames = _frames;
            _frames = [];
        }
        AppLog.Write($"record stop: frames={frames.Count} {Describe(frames, _mic.SampleRate)} cancelled={_cancelRecording}");
        if (_cancelRecording)
        {
            _cancelRecording = false; // the stop button discards the recording
            return;
        }
        if (frames.Count == 0) return;
        if (IsEnrolling)
        {
            _ = HandleEnrollmentRecordingAsync(frames, _mic.SampleRate);
            return;
        }
        _ = ProcessAudioAsync(frames, _mic.SampleRate, _stopTimestamp);
    }

    private async Task SendLiveChunkAsync()
    {
        List<float[]> frames;
        lock (_framesLock) frames = [.. _frames];
        if (_liveInFlight || frames.Count == 0) return;
        _liveCts?.Cancel();
        var cts = new CancellationTokenSource();
        _liveCts = cts;
        _liveInFlight = true;
        try
        {
            var request = await Task.Run(() => Convert(frames, _mic.SampleRate, PipelineMode.Transcribe), cts.Token);
            var text = "";
            await foreach (var e in _pipeline.RunAsync(request, cts.Token))
            {
                if (e is TextDelta d && IsRecording && !cts.IsCancellationRequested)
                {
                    text += d.Text;
                    LiveText = text;
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ModelException or HttpRequestException)
        {
            // Ignore errors during live preview: the final transcription catches up.
        }
        finally
        {
            if (_liveCts == cts) _liveInFlight = false;
        }
    }

    private void OnMicFrame(float[] frame)
    {
        if (IsRecordingUnsafe) lock (_framesLock) _frames.Add(frame);
        var vad = _vad;
        if (vad is null) return;
        var result = vad.Process(frame, _mic.SampleRate, _speakingForVad);
        LogSpeechLevel(frame, vad);
        switch (result.Event)
        {
            case VadEvent.SpeechStarted:
                AppLog.Write($"vad: speech started (floor={vad.FloorDb:0.0} dB, level={VoiceActivityDetector.LevelDb(frame):0.0} dB)");
                Post(() =>
                {
                    if (_vad != vad) return;
                    StopVoice();
                    VadState = VadState.Speech;
                });
                break;
            case VadEvent.SpeechEnded:
                AppLog.Write($"vad: speech ended, {Describe(result.Frames!, _mic.SampleRate)}, pause={result.SilenceMs:0} ms");
                // Latency counts from the real end of speech, including the pause wait.
                var stop = _time.GetTimestamp() - (long)(result.SilenceMs / 1000 * _time.TimestampFrequency);
                var frames = result.Frames!.ToList();
                var rate = _mic.SampleRate;
                Post(() =>
                {
                    if (_vad != vad) return;
                    VadState = VadState.Listening;
                    _ = ProcessAudioAsync(frames, rate, stop);
                });
                break;
            case VadEvent.SpeechDropped:
                AppLog.Write("vad: burst too short, dropped");
                Post(() => { if (_vad == vad) VadState = VadState.Listening; });
                break;
        }
    }

    // Diagnostic: one log line per second of hands-free speech (capture thread only).
    private int _levelFrames;
    private double _levelMin = 0, _levelMax = -200;

    private void LogSpeechLevel(float[] frame, VoiceActivityDetector vad)
    {
        var db = VoiceActivityDetector.LevelDb(frame);
        _levelMin = Math.Min(_levelMin, db);
        _levelMax = Math.Max(_levelMax, db);
        if (++_levelFrames * frame.Length < _mic.SampleRate) return;
        // Once a second, in speech and while waiting for it, so a voice that never starts
        // a question can be diagnosed from the log (threshold = start or pause threshold).
        AppLog.Write(vad.InSpeech
            ? $"vad: in speech, last 1 s min={_levelMin:0.0} max={_levelMax:0.0} dB, pause={vad.SilenceMs:0} ms, floor={vad.FloorDb:0.0}, threshold={vad.ThresholdDb:0.0}"
            : $"vad: waiting, last 1 s min={_levelMin:0.0} max={_levelMax:0.0} dB, floor={vad.FloorDb:0.0}, threshold={vad.ThresholdDb:0.0}, speaking={_speakingForVad}");
        _levelFrames = 0;
        _levelMin = 0;
        _levelMax = -200;
    }

    // Read from the capture thread; set on the UI thread before the mic starts/stops.
    private volatile bool _isRecordingUnsafe;
    private bool IsRecordingUnsafe => _isRecordingUnsafe;
    partial void OnIsRecordingChanged(bool value)
    {
        _isRecordingUnsafe = value;
        OnPropertyChanged(nameof(EnrollCanRecord));
        OnPropertyChanged(nameof(EnrollRecordLabel));
    }

    private void OnMicFailed(Exception e)
    {
        Error = e.Message;
        if (IsRecording)
        {
            _cancelRecording = true;
            StopRecording();
        }
        Listening = false;
        _mic.Stop();
    }

    // ---- Hands-free ---------------------------------------------------------------------

    private void StartListening()
    {
        try
        {
            _vad = new VoiceActivityDetector();
            _mic.Start();
            AppLog.Write($"listen start: rate={_mic.SampleRate} comms={_mic.CommunicationsMode}");
            VadState = VadState.Listening;
        }
        catch (MicrophoneUnavailableException e)
        {
            _vad = null;
            Error = e.Message;
            Listening = false;
        }
    }

    private void StopListening()
    {
        _vad = null;
        VadState = VadState.Off;
        if (!IsRecording) _mic.Stop();
    }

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
    private async Task ProcessAudioAsync(List<float[]> frames, int sampleRate, long stopTimestamp)
    {
        IsProcessing = true;
        SetStreamingText("");
        StreamingQuestion = "";
        StreamingSearches = SearchLines.Empty;
        var mode = Mode;
        // A proposed search is answered by the next recording only.
        var pending = _pendingSearch;
        _pendingSearch = null;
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
        // Conversation mode: the turns so far go with the request; the generation tells whether
        // the conversation was started over while this answer was being made.
        IReadOnlyList<ConversationTurn>? history =
            mode == PipelineMode.Answer && ConversationEnabled ? [.. _conversation.Turns] : null;
        var generation = _conversation.Generation;
        try
        {
            var relay = mode == PipelineMode.Answer && Relay;
            var request = await Task.Run(
                () => Convert(frames, sampleRate, mode, speak && Expressive, relay), cts.Token);
            request = request with
            {
                WebSearch = relay && WebSearch, Pending = pending, History = history,
                RecognizeSpeakers = mode == PipelineMode.Answer && RecognizeSpeakers,
                PreviousSpeakerId = _previousSpeakerId,
            };
            AppLog.SaveRecording(request.Wav);
            AppLog.Write($"send {mode}: audio={request.AudioMs} ms, convert={request.ConvertMs} ms, wav={request.Wav.Length} bytes, expressive={request.Expressive}, relay={request.Relay}, webSearch={request.WebSearch}, pending={(pending is null ? "-" : pending.Query)}, recognize={request.RecognizeSpeakers}");
            var tStart = _time.GetTimestamp();
            double? clientFirstTokenMs = null;
            await foreach (var e in _pipeline.RunAsync(request, cts.Token))
            {
                switch (e)
                {
                    case QuestionReady q:
                        question = q.Text;
                        StreamingQuestion = q.Text;
                        break;
                    case SpeakerIdentified who:
                        speaker = who.Result;
                        AppLog.Write($"speaker: {(who.Result.Known ? who.Result.Name : "unknown")} score={who.Result.Score} skipped={who.Result.Skipped} error={who.Result.Error} in {who.Result.Ms} ms");
                        break;
                    case SearchStarted started:
                        searches = searches with { Searches = [.. searches.Searches, started.Query] };
                        StreamingSearches = searches;
                        break;
                    case SearchProposed proposed:
                        _pendingSearch = proposed.Pending;
                        searches = searches with { Proposed = proposed.Pending.Query };
                        StreamingSearches = searches;
                        AppLog.Write($"search proposed: {proposed.Pending.Query}");
                        break;
                    case TextDelta d:
                        clientFirstTokenMs ??= _time.GetElapsedTime(tStart).TotalMilliseconds;
                        full += d.Text;
                        SetStreamingText(mode == PipelineMode.Answer ? SoundTags.StripForDisplay(full) : full);
                        if (speak) foreach (var chunk in chunker.Feed(full, false)) _speech.Enqueue(chunk, msg);
                        break;
                    case Completed c:
                        answerFrom = c.Stats.AnswerFrom;
                        AppLog.Write($"done: question=\"{question}\" text=\"{(full.Length > 200 ? full[..200] + "…" : full)}\" first={c.Stats.FirstTokenMs} gen={c.Stats.GenerateMs} tokens={c.Stats.PromptTokens}->{c.Stats.CompletionTokens} from={c.Stats.AnswerFrom}");
                        var total = _time.GetElapsedTime(tStart).TotalMilliseconds;
                        stats.Update(s => s with { Server = c.Stats, ClientFirstTokenMs = clientFirstTokenMs, ClientTotalMs = total });
                        break;
                }
            }
            if (full.Length > 0 && speak)
                foreach (var chunk in chunker.Feed(full, true)) _speech.Enqueue(chunk, msg);
            if (full.Length == 0)
            {
                AppLog.Write("empty transcript: nothing to show");
                Error = "Gemma n'a rien renvoyé pour cet enregistrement (aucun texte).";
            }
            if (full.Length > 0)
            {
                var shown = mode == PipelineMode.Answer ? SoundTags.StripForDisplay(full) : full;
                // Conversation mode: remember the turn, unless the conversation was started over
                // (or the option turned off) while this answer was being made, or the answer was
                // made from the audio because the question could not be transcribed.
                int? turn = null;
                if (history is not null && ConversationEnabled && generation == _conversation.Generation
                    && question.Length > 0 && answerFrom == "text")
                {
                    _conversation.Add(new ConversationTurn(question, shown));
                    turn = _conversation.Count;
                    OnPropertyChanged(nameof(CanStartNewConversation));
                }
                // Who spoke last (greeting only when it changes); not updated if the conversation was
                // started over while this answer was being made.
                if (mode == PipelineMode.Answer && generation == _conversation.Generation)
                    _previousSpeakerId = SpeakerTracking.Next(_previousSpeakerId, speaker);
                var number = ExchangeCount + 1;
                Exchanges.Insert(0, mode == PipelineMode.Answer
                    ? new ExchangeViewModel(number, null, question, shown, stats, searches, turn,
                        speaker is { Known: true } ? speaker.Name : null)
                    : new ExchangeViewModel(number, full, null, null, stats));
                OnPropertyChanged(nameof(ExchangeCount));
            }
            SetStreamingText("");
            StreamingQuestion = "";
            StreamingSearches = SearchLines.Empty;
            LiveText = "";
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer question, or stopped.
            AppLog.Write("answer cancelled");
        }
        catch (ModelException e)
        {
            AppLog.Write($"model error: {e.Message}");
            Error = e.Message;
            SetStreamingText("");
            StreamingQuestion = "";
            StreamingSearches = SearchLines.Empty;
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            Error = $"LiteLLM unreachable: {e.Message}";
            SetStreamingText("");
            StreamingQuestion = "";
            StreamingSearches = SearchLines.Empty;
        }
        finally
        {
            if (_currentMessageId == msg.Id) IsProcessing = false;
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

    // ---- Preferences --------------------------------------------------------------------

    private void QueueSave()
    {
        if (!_initialized) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SavePreferences()
    {
        _saveTimer.Stop();
        try
        {
            new UserPreferences
            {
                Voice = string.IsNullOrEmpty(Voice) ? null : Voice,
                Chunking = TtsChunkingId,
                Expressive = Expressive,
                Relay = Relay,
                WebSearch = WebSearch,
                Conversation = ConversationEnabled,
                RecognizeSpeakers = RecognizeSpeakers,
                HandsFree = HandsFree,
                LiveEnabled = LiveEnabled,
            }.Save(_preferencesPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.WriteLine($"[preferences] {e.Message}");
        }
    }

    private void Post(Action action) => _dispatcher.InvokeAsync(action);

    public void Dispose()
    {
        if (_saveTimer.IsEnabled) SavePreferences();
        _answerCts?.Cancel();
        _liveCts?.Cancel();
        _speech.Stop();
        _mic.Dispose();
        _playback.Dispose();
        _speakers.Dispose();
    }
}
