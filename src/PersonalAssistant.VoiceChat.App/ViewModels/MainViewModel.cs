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

namespace PersonalAssistant.VoiceChat.App.ViewModels;

public enum VadState { Off, Listening, Speech }

/// <summary>A voice in the Voix list (Group: "Profils Voice Studio", "Alias OpenAI", or "" for
/// the current voice when it is not in the list).</summary>
public sealed record VoiceOption(string Id, string Display, string Group);

/// <summary>A Découpage choice.</summary>
public sealed record ChunkingOption(string Id, string Label, string Help);
public sealed record ReactivityOption(string Id, string Label, string Help);

/// <summary>Application state and behaviour (port of the web UI's main component).</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public const int LiveIntervalMs = 5000;

    private readonly Dispatcher _dispatcher;
    private readonly AnswerPipeline _pipeline;
    private readonly DiagnosticsRunner _diagnostics;
    private readonly VoiceStudioClient _voiceStudio;
    /// <summary>The short spoken reactions played when a hands-free question is submitted (« Accusé de réception »).</summary>
    private readonly Acknowledgements _ack;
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
    /// <summary>How loud the assistant's own voice reaches the microphone: learned while it speaks, used to raise the
    /// speech start threshold over its echo (capture thread; reset when a device changes).</summary>
    private readonly EchoEstimator _echo = new();
    /// <summary>The early transcript of the hands-free recording in progress (started when a pause begins).</summary>
    private readonly EarlyTranscripts _early = new();
    /// <summary>The speech in progress started while the assistant was speaking, and when (capture thread).</summary>
    private bool _speechOverAssistant;
    private long _speechStartTs;
    /// <summary>The assistant's voice or a replay is playing: voice detection uses the raised threshold.</summary>
    private bool _speakingForVad => (_voiceForVad && !_answerPausedForVad) || _replayForVad;

    // Voices from Voice Studio (null until loaded), filtered by VOICE_STUDIO_VOICES.
    private VoiceList? _voiceList;

    // The search Gemma proposed in the last answer: the next recording is the user's reply.
    private PendingSearch? _pendingSearch;

    // « Carnets NotebookLM »: the proxy's NotebookLM tools, the notebook titles, and a question waiting for the user to
    // say which notebook.
    private readonly NotebookClient? _notebookClient;
    private readonly NotebookCatalog? _notebookCatalog;
    private PendingNotebook? _pendingNotebook;
    private readonly NotebookOpener _notebookOpener = new(ChromeLocator.Find, info => Process.Start(info)?.Dispose());

    // Speaker recognition: who spoke in the last completed answer (greeting only when it changes), and
    // the voice enrolment in progress.
    private readonly SpeakerIdentifier _speakers;
    private string? _previousSpeakerId;
    private readonly List<byte[]> _enrollWavs = [];
    private bool _resumeListeningAfterEnroll;
    private bool _speakersLoaded;

    // Saved conversations, the voice kept for each answer, and replay.
    private readonly ConversationStore _store;
    private readonly ConversationLibrary _library;
    private readonly AnswerRecorder _recorder = new();
    private readonly ReplayPlayer _replay;
    // Answers whose voice is still playing: message id -> the entry it belongs to.
    private readonly Dictionary<string, (string ConversationId, int Number)> _pendingAnswerAudio = [];
    private volatile bool _voiceForVad;
    private volatile bool _replayForVad;

    // Current answer.
    private CancellationTokenSource? _answerCts;
    private string? _currentMessageId;

    // Coalesced streaming text updates (at most one per rendered frame).
    private string _pendingStreamingText = "";
    private bool _streamingUpdateQueued;

    /// <param name="appDirectory">Where a relative <c>SPEAKER_MODEL</c> starts (the folder holding <c>.env</c>);
    /// the application folder when null.</param>
    /// <param name="conversationsRoot">Where conversations are saved; <see cref="ConversationStore.DefaultRoot"/> when null.</param>
    public MainViewModel(AppSettings settings, HttpClient llmHttp, HttpClient voiceHttp, string preferencesPath,
        string? appDirectory = null, string? conversationsRoot = null)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        Settings = settings;
        _preferencesPath = preferencesPath;
        _serverEditor = new ServerSettingsEditor(
            Path.Combine(appDirectory ?? AppContext.BaseDirectory, AppSettings.DotEnvFileName),
            Path.Combine(Path.GetDirectoryName(Path.GetFullPath(preferencesPath))!, ServerSettingsEditor.OverridesFileName),
            AppSettings.ProcessEnvironment(), settings);
        var llm = new LiteLlmClient(llmHttp, settings.LiteLlmBaseUrl, settings.LiteLlmApiKey, () => AssistantName);
        _llm = llm;
        var search = settings.WebSearchConfigured
            ? new WebSearchClient(llmHttp, settings.LiteLlmBaseUrl, settings.LiteLlmApiKey, settings.WebSearchTool, settings.WebSearchMaxResults)
            : null;
        // The model and the profile file load in the background warm-up, never on the UI thread.
        _speakers = SpeakerRecognition.Create(settings, appDirectory ?? AppContext.BaseDirectory);
        _pageBrowser = new PersonalAssistant.VoiceChat.Browser.PlaywrightPageBrowser(settings.BrowserChannel);
        // Whisper uses the LLM client's HttpClient (same timeouts); null when WHISPER_URL is empty.
        var whisper = settings.WhisperConfigured ? new WhisperClient(llmHttp, settings) : null;
        WhisperAvailable = whisper is not null;
        _notebookClient = settings.NotebooksConfigured
            ? new NotebookClient(llmHttp, settings.LiteLlmBaseUrl, settings.LiteLlmApiKey, settings.NotebookServer,
                settings.NotebookListTool, settings.NotebookAskTool, () => AssistantName)
            : null;
        _notebookCatalog = _notebookClient is null ? null
            : new NotebookCatalog(_notebookClient.ListAsync, TimeSpan.FromSeconds(settings.NotebookListCacheS));
        if (_notebookCatalog is not null) _notebookCatalog.Changed += () => Post(UpdateNotebooks);
        _pipeline = new AnswerPipeline(llm, settings, searchClient: search, speakers: _speakers, pageBrowser: _pageBrowser, whisper: whisper,
            notebookClient: _notebookClient, notebookCatalog: _notebookCatalog);
        InitNudges(llm);
        _voiceStudio = new VoiceStudioClient(voiceHttp, settings);
        _ack = new Acknowledgements(_voiceStudio);
        _diagnostics = new DiagnosticsRunner(llm, settings, _voiceStudio, search, _speakers, whisper, appDirectory,
            // The Vosk recognizer exists once the voice commands are set up; the check then looks at its folder.
            commands: () => _commandRecognizer,
            // Set when the control server is up (App.xaml.cs); a port that refused to bind leaves it null.
            controlPortListening: () => ControlPortUp);
        _playback = new PlaybackEngine();
        _speech = new SpeechQueue(_voiceStudio, _playback, SynthesisVoice);
        _speech.SpeakingChanged += s =>
        {
            _voiceForVad = s;
            Report(s ? "voice_started" : "voice_stopped");
            Post(() =>
            {
                IsSpeaking = s;
                if (!s)
                {
                    FinishAnswerAudio();
                    NudgeVoiceStopped();
                }
            });
        };
        _speech.ChunkScheduled += _recorder.Add;
        _replay = new ReplayPlayer(_playback, log: AppLog.Write);
        _replay.Changed += () =>
        {
            _replayForVad = _replay.IsReplaying;
            Post(OnReplayChanged);
        };
        _replay.Error += e => Post(() => Error = e);
        _store = new ConversationStore(conversationsRoot ?? ConversationStore.DefaultRoot, AppLog.Write);
        _store.SaveFailed += e => Post(() => Error = e);
        _library = new ConversationLibrary(_store);
        _library.Changed += RefreshConversations;
        AppLog.Write($"conversations: {_library.Items.Count} in {_store.Root}{(_store.ReadOnly ? " (read-only)" : "")}");
        _speech.Error += e => Post(() => Error = e);
        _speech.StatsChanged += (id, tts) => Post(() =>
        {
            if (tts.FirstAudioMs is { } first && StatsFor(id).Stats.Tts?.FirstAudioMs is null)
                AppLog.Write($"tts: first sound of the answer {first:0} ms after the end of speech");
            StatsFor(id).Update(m => m with { Tts = tts });
        });
        _playback.Failed += e => Post(() => Error = e);
        _playback.OutputDeviceChanged += _echo.Reset;
        _mic.FrameAvailable += OnMicFrame;
        _mic.Failed += e => Post(() => OnMicFailed(e));

        WebView = new WebViewViewModel(Post, (type, data) => Report(type, data));
        WebView.PropertyChanged += OnWebViewPropertyChanged;
        var prefs = UserPreferences.Load(preferencesPath);
        InitProfiles(prefs, preferencesPath);
        Voice = prefs.Voice ?? "";
        TtsChunkingId = prefs.Chunking;
        ReactivityId = prefs.Reactivity;
        VoicesUrl = prefs.VoicesUrl ?? settings.VoicesEndpoint;
        Expressive = prefs.Expressive;
        Relay = prefs.Relay;
        WebSearch = prefs.WebSearch;
        BrowsePages = prefs.BrowsePages;
        AutoSearch = prefs.AutoSearch;
        UseWhisper = prefs.Transcriber != Transcribers.Gemma;
        ShowWebView = prefs.ShowWebView;
        Notebooks = prefs.Notebooks;
        WebView.Enabled = ShowWebView;
        CiteMemory = prefs.CiteMemory;
        AcknowledgeEnabled = prefs.Acknowledge;
        MinimizeToTray = prefs.MinimizeToTray;
        _trayNoticeShown = prefs.TrayNoticeShown;
        InitVoiceCommands(appDirectory ?? AppContext.BaseDirectory, prefs.VoiceCommands);
        InitUpdates(prefs);
        ConversationEnabled = prefs.Conversation;
        RecognizeSpeakers = prefs.RecognizeSpeakers;
        HandsFree = prefs.HandsFree;
        LiveEnabled = prefs.LiveEnabled;
        VoiceDisplay = VoiceDisplays.Resolve(prefs.VoiceDisplay, prefs.Face);
        VoiceDisplayColor = VoiceDisplayColors.Resolve(prefs.VoiceDisplayColor);
        _playback.SetFace(VoiceDisplays.UsesMouthAnalysis(VoiceDisplay));
        _faceModelPath = string.IsNullOrWhiteSpace(prefs.FaceModelPath) ? null : prefs.FaceModelPath;
        _builtInHead = prefs.FaceBuiltIn == FemaleHead ? FemaleHead : MaleHead;
        if (FaceEnabled) _ = LoadFaceModelAsync(_faceModelPath);
        ListPaneWidth = Math.Max(prefs.ListPaneWidth, MinListPaneWidth);
        WebViewHeight = Math.Max(prefs.WebViewHeight, MinWebViewHeight);
        SideView = SideViews.Contains(prefs.SideView) ? prefs.SideView : ConversationsView;
        SideBarOpen = prefs.SideBarOpen;
        HistoryPaneWidth = Math.Max(prefs.HistoryPaneWidth, MinHistoryPaneWidth);
        HistoryOpen = prefs.HistoryOpen;
        RefreshConversations();
        RefreshServerSettings();
        SettingsErrors = string.Join(Environment.NewLine, settings.Validate());

        _durationTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _durationTimer.Tick += (_, _) => Duration++;
        _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(LiveIntervalMs) };
        _liveTimer.Tick += async (_, _) => await SendLiveChunkAsync();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => SavePreferences();
        _initialized = true;
        _ = CheckBrowserAsync();
        if (_notebookCatalog is not null) _ = _notebookCatalog.RefreshAsync(); // the titles, read in the background
        else NotebooksStatus = "NOTEBOOK_SERVER, NOTEBOOK_LIST_TOOL ou NOTEBOOK_ASK_TOOL est vide dans .env";
    }

    private readonly bool _initialized;

    public AppSettings Settings { get; }
    public MicrophoneCapture Microphone => _mic;
    /// <summary>Entries of the current conversation, newest first.</summary>
    public ObservableCollection<ExchangeViewModel> Exchanges { get; } = [];
    public int ExchangeCount => Exchanges.Count;
    /// <summary>The saved conversations (left pane), the most recently used first.</summary>
    public ObservableCollection<ConversationItemViewModel> Conversations { get; } = [];
    private Conversation _conversation => _library.Turns;
    public const double MinListPaneWidth = 220;

    /// <summary>Width of the side bar (the divider's position), remembered.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SideBarWidth))]
    public partial double ListPaneWidth { get; set; } = 300;

    /// <summary>The side bar column's width: the remembered width, or 0 while the side bar is hidden.</summary>
    public double SideBarWidth
    {
        get => SideBarOpen ? ListPaneWidth : 0;
        set { if (SideBarOpen && value >= MinListPaneWidth) ListPaneWidth = value; }
    }

    public double SideBarMinWidth => SideBarOpen ? MinListPaneWidth : 0;

    // ---- Web view: docked under the chat messages (right pane), floating when that pane is hidden, or the whole window ----

    public const double MinWebViewHeight = 140;

    /// <summary>Height of the web view docked under the chat messages (the divider's position), remembered.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(WebViewDockHeight))]
    public partial double WebViewHeight { get; set; } = 260;

    /// <summary>The docked web view's row: its remembered height while it is shown in the right pane, else 0.</summary>
    public double WebViewDockHeight
    {
        get => WebViewDocked ? WebViewHeight : 0;
        set { if (WebViewDocked && value >= MinWebViewHeight) WebViewHeight = value; }
    }

    /// <summary>The web view sits at the bottom of the open history pane, under the chat messages (which get shorter).</summary>
    public bool WebViewDocked => WebView.Visible && !WebView.Expanded && HistoryOpen;
    /// <summary>With the history pane hidden, the web view floats in the bottom-right corner.</summary>
    public bool WebViewFloating => WebView.Visible && !WebView.Expanded && !HistoryOpen;
    /// <summary>The web view fills the window.</summary>
    public bool WebViewFull => WebView.Visible && WebView.Expanded;

    private void OnWebViewPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(WebViewViewModel.Visible) or nameof(WebViewViewModel.Expanded))) return;
        OnPropertyChanged(nameof(WebViewDocked));
        OnPropertyChanged(nameof(WebViewFloating));
        OnPropertyChanged(nameof(WebViewFull));
        OnPropertyChanged(nameof(WebViewDockHeight));
    }

    /// <summary>The ⛶ button: the web view fills the window, or goes back to its corner.</summary>
    [RelayCommand]
    private void ToggleWebViewExpanded() => SetWebViewExpanded(!WebView.Expanded);

    /// <summary>Enlarges or shrinks the web view; false when no page is shown (nothing to enlarge).</summary>
    internal bool SetWebViewExpanded(bool expanded)
    {
        if (expanded && !WebView.Visible) return false;
        WebView.Expanded = expanded;
        return true;
    }

    // ---- History pane (right): the selected conversation's entries, can be hidden ----

    public const double MinHistoryPaneWidth = 300;

    /// <summary>Width of the history pane (its divider's position), remembered.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HistoryWidth))]
    public partial double HistoryPaneWidth { get; set; } = 420;

    /// <summary>The history pane is shown (remembered).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HistoryWidth), nameof(HistoryMinWidth), nameof(WebViewDocked), nameof(WebViewFloating),
        nameof(WebViewDockHeight))]
    public partial bool HistoryOpen { get; set; } = true;

    /// <summary>The history column's width: the remembered width, or 0 while the pane is hidden.</summary>
    public double HistoryWidth
    {
        get => HistoryOpen ? HistoryPaneWidth : 0;
        set { if (HistoryOpen && value >= MinHistoryPaneWidth) HistoryPaneWidth = value; }
    }

    public double HistoryMinWidth => HistoryOpen ? MinHistoryPaneWidth : 0;

    [RelayCommand]
    private void ToggleHistory() => HistoryOpen = !HistoryOpen;

    partial void OnHistoryPaneWidthChanged(double value) => QueueSave();
    partial void OnHistoryOpenChanged(bool value) => QueueSave();

    // ---- Side bar: conversations, with Réglages, Voix reconnues and the tools in its bottom menu ----

    public const string ConversationsView = "conversations";
    /// <summary>« Assistant »: who the assistant is (name, character, tu/vous, phrases), its voice, face and way of answering.</summary>
    public const string AssistantView = "assistant";
    public const string SettingsView = "settings";
    public const string VoicesView = "voices";
    public const string ServerView = "server";
    public const string DiagnosticsView = "diagnostics";
    /// <summary>« Journal »: the app log inside the window.</summary>
    public const string LogView = "journal";
    private static readonly string[] SideViews = [ConversationsView, AssistantView, SettingsView, VoicesView, ServerView, DiagnosticsView, LogView];

    /// <summary>What the side bar shows: conversations, Réglages, Voix reconnues, Serveur or Vérifications (remembered).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConversationsActive), nameof(AssistantActive), nameof(SettingsActive), nameof(VoicesActive), nameof(ServerActive),
        nameof(DiagnosticsActive), nameof(LogActive), nameof(SideViewTitle), nameof(ToolViewActive))]
    public partial string SideView { get; set; } = ConversationsView;

    /// <summary>The side bar is shown (clicking the active icon hides it; remembered).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConversationsActive), nameof(AssistantActive), nameof(SettingsActive), nameof(VoicesActive), nameof(ServerActive),
        nameof(DiagnosticsActive), nameof(LogActive), nameof(SideBarWidth), nameof(SideBarMinWidth), nameof(ToolViewActive))]
    public partial bool SideBarOpen { get; set; } = true;

    public bool ConversationsActive => SideBarOpen && SideView == ConversationsView;
    public bool AssistantActive => SideBarOpen && SideView == AssistantView;
    public bool SettingsActive => SideBarOpen && SideView == SettingsView;
    public bool VoicesActive => SideBarOpen && SideView == VoicesView;
    public bool ServerActive => SideBarOpen && SideView == ServerView;
    public bool DiagnosticsActive => SideBarOpen && SideView == DiagnosticsView;
    public bool LogActive => SideBarOpen && SideView == LogView;

    /// <summary>The app version (e.g. "0.1.2"), from the assembly's informational version without the commit.</summary>
    public static string AppVersion { get; } = (typeof(MainViewModel).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "")
        .Split('+')[0];

    /// <summary>The full informational version, with the commit it was built from when known.</summary>
    public static string AppBuild { get; } = typeof(MainViewModel).Assembly
        .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? AppVersion;

    public string VersionLabel => $"POWERED BY GEMMA 4 · V{AppVersion}";

    public string VersionToolTip => $"Version {AppBuild}";

    public string WindowTitle => $"Personal Assistant Voicechat {AppVersion}";

    public string SideViewTitle => SideView switch
    {
        AssistantView => "Assistant",
        SettingsView => "Réglages",
        VoicesView => "Voix reconnues",
        ServerView => "Serveur",
        DiagnosticsView => "Vérifications",
        LogView => "Journal",
        _ => "Conversations",
    };

    /// <summary>An item of the side bar's menu: shows that view, or goes back to the conversations when it is the one
    /// already shown (the side bar is hidden with <see cref="ToggleSideBarCommand"/>).</summary>
    [RelayCommand]
    private void ShowSideView(string? view)
    {
        view = SideViews.Contains(view) ? view! : ConversationsView;
        SideView = SideBarOpen && SideView == view ? ConversationsView : view;
        SideBarOpen = true;
    }

    /// <summary>Shows that view in the side bar, opening it, whatever is shown now (a check run shows its progress).</summary>
    private void OpenSideView(string view)
    {
        SideView = view;
        SideBarOpen = true;
    }

    /// <summary>The side bar's collapse button, and the button that brings it back.</summary>
    [RelayCommand]
    private void ToggleSideBar() => SideBarOpen = !SideBarOpen;

    /// <summary>« Outils » in the side bar's menu is unfolded (Serveur, Vérifications, Journal); it unfolds by itself
    /// when one of them is shown.</summary>
    [ObservableProperty]
    public partial bool ToolsExpanded { get; set; }

    /// <summary>« Outils » in the side bar's menu: folds or unfolds Serveur, Vérifications and Journal.</summary>
    [RelayCommand]
    private void ToggleTools() => ToolsExpanded = !ToolsExpanded;

    public bool ToolViewActive => SideBarOpen && SideView is ServerView or DiagnosticsView or LogView;

    partial void OnSideViewChanged(string value)
    {
        if (value is ServerView or DiagnosticsView or LogView) ToolsExpanded = true;
        QueueSave();
        // Opening « Journal » reads the file: the view must show something before the first « Rafraîchir ».
        if (value == LogView) RefreshLog();
        // Opening « Serveur » reads the settings again (settings.env may have changed through an agent).
        if (value is ServerView or AssistantView && !HasServerEdits) RefreshServerSettings();
    }
    partial void OnSideBarOpenChanged(bool value) => QueueSave();

    // ---- Vérifications: is everything the app needs there? --------------------------------

    /// <summary>One line of the « Vérifications » view: what was checked, its result in French, how long it took and
    /// why it failed or does not apply. Red when it failed.</summary>
    public sealed record CheckLine(string Id, string Label, string Status, bool Failed, bool Skipped, string Detail)
    {
        /// <summary>The duration, as the view writes it (« 882 ms »).</summary>
        public string Duration { get; init; } = "";
        /// <summary>The tooltip: what the check tests and what to do when it fails.</summary>
        public string Help => DiagnosticsLabels.Help(Id);
    }

    /// <summary>The lines of the last check run (the startup warm-up until a manual run is made).</summary>
    public IReadOnlyList<CheckLine> Checks { get; private set; } = [];

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ChecksSummary), nameof(ChecksAtLabel), nameof(ChecksRunning),
        nameof(ChecksVerdict), nameof(ChecksHeadline), nameof(ChecksSubline), nameof(ChecksVerdictGlyph))]
    public partial bool ChecksAreRunning { get; set; }

    // ---- The verdict at the top of « Vérifications »: does it work, at a glance ----

    /// <summary>« running », « none » (never run), « ok » (everything that applies answers), « partial » (something failed
    /// but the app can still transcribe and answer) or « fail » (it cannot transcribe or answer). Colours the banner.</summary>
    public string ChecksVerdict => ChecksAreRunning ? "running"
        : ChecksRun is not { } run ? "none"
        : run.FailedCount == 0 ? "ok"
        : run.CanTranscribe && run.CanAnswer ? "partial"
        : "fail";

    public string ChecksHeadline => ChecksVerdict switch
    {
        "running" => "Vérification en cours…",
        "none" => "Pas encore vérifié",
        "ok" => "Tout fonctionne",
        "partial" => ChecksRun!.FailedCount == 1 ? "Ça fonctionne, avec un problème" : $"Ça fonctionne, avec {ChecksRun!.FailedCount} problèmes",
        _ => "Ça ne fonctionne pas",
    };

    public string ChecksSubline => ChecksVerdict switch
    {
        "running" => "Chaque service est interrogé, quelques secondes.",
        "none" => "Lance une vérification pour savoir si tout répond.",
        _ => ChecksRun!.CanTranscribe && ChecksRun.CanAnswer ? "L'assistant peut t'écouter et te répondre."
            : ChecksRun.CanTranscribe ? "L'assistant peut transcrire, mais pas répondre."
            : ChecksRun.CanAnswer ? "L'assistant peut répondre, mais pas t'écouter."
            : "L'assistant ne peut ni t'écouter ni répondre.",
    };

    /// <summary>The banner's glyph (Segoe Fluent Icons): a check, a warning, an error, a clock or a question.</summary>
    public string ChecksVerdictGlyph => ChecksVerdict switch
    {
        "ok" => "\uE73E", "partial" => "\uE7BA", "fail" => "\uE711", "running" => "\uE895", _ => "\uE9CE",
    };

    public int ChecksOkCount => ChecksRun?.OkCount ?? 0;
    public int ChecksFailedCount => ChecksRun?.FailedCount ?? 0;
    public int ChecksSkippedCount => ChecksRun?.SkippedCount ?? 0;

    /// <summary>The summary line of the last run (« 8 ok, 1 échoué… »), empty before any run.</summary>
    [ObservableProperty]
    public partial string ChecksSummary { get; private set; } = "";

    /// <summary>When the last run finished (« Vérifications du 26/11 14:02 »), or « en cours » while one runs.</summary>
    public string ChecksAtLabel => ChecksRun is null ? "" : $"Vérifications du {ChecksRun.At.LocalDateTime:dd/MM HH:mm}";

    /// <summary>A run is going: the view says so and a second click joins it instead of starting another.</summary>
    public bool ChecksRunning => ChecksAreRunning;

    /// <summary>The last run, in memory for the window, the state and an agent.</summary>
    /// <summary>The steps of the last run, kept so the view can be opened again and so the control point can
    /// report them (the adapter publishes a run that ended before it came up).</summary>
    internal DiagnosticsRun? ChecksRun { get; private set; }

    private Task<DiagnosticsRun>? _checksTask;

    /// <summary>Runs the checks now (the « Vérifications » button, and an agent's run_checks). A run already going is
    /// joined rather than started twice. Never blocks a question in progress: this runs on its own.</summary>
    public Task<DiagnosticsRun> RunChecksAsync()
    {
        if (_checksTask is { } running) return running;
        OpenSideView(DiagnosticsView); // the user sees the run going, whoever started it
        ChecksAreRunning = true;
        // On demand: only the voice in use (synthesising every allowed voice is slow and noisy); startup checks them all.
        IReadOnlyList<string> voices = [SynthesisVoice()];
        _checksTask = Task.Run(() => _diagnostics.RunAsync(voices));
        _ = _checksTask.ContinueWith(t => Post(() => ShowRun(t.IsCompletedSuccessfully ? t.Result : null)));
        return _checksTask;
    }

    /// <summary>Starts or joins a check run from the window.</summary>
    [RelayCommand]
    private Task RunChecks() => RunChecksAsync();

    /// <summary>Puts a finished run in the view, and reports it to an agent following the app.</summary>
    private void ShowRun(DiagnosticsRun? run)
    {
        ChecksAreRunning = false;
        _checksTask = null;
        if (run is null) return;
        // The « relais spéculatif » check decides whether the pipeline may open the continuation early.
        if (run.Steps.FirstOrDefault(s => s.Id == CheckIds.RelaySpeculative) is { Skipped: false } probe)
            _pipeline.SpeculativeSupported = probe.Ok;
        ChecksRun = run;
        // Problems first, so they are seen without scrolling; then what works; then what is not configured.
        Checks = [.. run.Steps.Select(s => new CheckLine(s.Id, DiagnosticsLabels.For(s.Id), DiagnosticsLabels.Status(s),
            !s.Ok && !s.Skipped, s.Skipped, s.Skipped ? DiagnosticsLabels.SkippedReason(s) : s.Error ?? "")
        { Duration = $"{s.ElapsedMs:0} ms" }).OrderBy(c => c.Failed ? 0 : c.Skipped ? 2 : 1)];
        ChecksSummary = run.Summary;
        OnPropertyChanged(nameof(Checks));
        OnPropertyChanged(nameof(ChecksAtLabel));
        foreach (var name in new[] { nameof(ChecksVerdict), nameof(ChecksHeadline), nameof(ChecksSubline), nameof(ChecksVerdictGlyph),
                     nameof(ChecksOkCount), nameof(ChecksFailedCount), nameof(ChecksSkippedCount) })
            OnPropertyChanged(name);
        foreach (var s in run.Steps.Where(s => !s.Ok && !s.Skipped))
            Report("check_failed", new { id = s.Id, label = DiagnosticsLabels.For(s.Id), error = s.Error });
    }

    // ---- Journal: the app log inside the window -----------------------------------------

    /// <summary>How many lines the « Journal » view shows (the most recent ones).</summary>
    public const int LogLines = 500;

    /// <summary>What « Copier » puts on the clipboard at most, so a whole log fits into another chat.</summary>
    public const int LogCopyBytes = 200 * 1024;

    /// <summary>One line of the log view: its text (key values hidden) and whether to draw it in red.</summary>
    public sealed record LogLine(string Text, bool Failed);

    /// <summary>The lines shown, newest first.</summary>
    public IReadOnlyList<LogLine> LogLinesShown { get; private set; } = [];

    /// <summary>How many older lines the view does not show (« 120 lignes plus anciennes non affichées »).</summary>
    [ObservableProperty]
    public partial string LogHiddenLabel { get; private set; } = "";

    /// <summary>The full path of the log file, above the lines.</summary>
    public string LogPath => AppLog.LogPath;

    private List<string> _logRaw = [];

    /// <summary>Reads the end of the log file again (opening the view, « Rafraîchir », and for an agent).</summary>
    public void RefreshLog()
    {
        _logRaw = [.. AppLogReader.Tail(AppLog.LogPath, LogLines)];
        int total = AppLogReader.CountLines(AppLog.LogPath);
        int hidden = Math.Max(0, total - _logRaw.Count);
        LogHiddenLabel = hidden > 0 ? $"{hidden} lignes plus anciennes non affichées" : "";
        var secrets = LogRedaction.SecretValues(Settings);
        LogLinesShown = [.. _logRaw.Select(l =>
        {
            var text = LogRedaction.Redact(l, secrets);
            return new LogLine(text, LogFailureLines.IsFailure(text));
        })];
        OnPropertyChanged(nameof(LogLinesShown));
        OnPropertyChanged(nameof(LogPath));
    }

    /// <summary>Reads the log again so a problem still going can be followed without closing the view.</summary>
    [RelayCommand]
    private void RefreshLogCommand() => RefreshLog();

    /// <summary>The log as plain text for another program: the newest part, capped at 200 ko, keys hidden. The same text
    /// an agent gets from get_log.</summary>
    public string LogClipboardText(int maxBytes = LogCopyBytes)
    {
        var secrets = LogRedaction.SecretValues(Settings);
        // Newest lines first, oldest last: keep the newest ones that fit.
        var sb = new System.Text.StringBuilder();
        int used = 0;
        int taken = 0;
        foreach (var line in _logRaw)
        {
            var text = LogRedaction.Redact(line, secrets);
            int size = System.Text.Encoding.UTF8.GetByteCount(text) + 1;
            if (used + size > maxBytes) break;
            sb.Append(text).AppendLine();
            used += size;
            taken++;
        }
        if (taken < _logRaw.Count)
            sb.Insert(0, $"(les {taken} lignes les plus récentes sur {_logRaw.Count} ; journal limité à {maxBytes / 1024} ko)\n");
        return sb.ToString();
    }

    /// <summary>« Copier »: puts the log on the clipboard so it can be pasted into another AI chat.</summary>
    [RelayCommand]
    private void CopyLog()
    {
        RefreshLog();
        try { System.Windows.Clipboard.SetText(LogClipboardText()); }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            // The clipboard is momentarily locked by another app; nothing to do.
        }
    }

    /// <summary>« Affichage de la voix »: what the record card shows (<see cref="VoiceDisplays"/>): "face" (the 3D head),
    /// "eye", "orb", "ring" or "waveform". Belongs to each person (remembered).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(FaceEnabled), nameof(ShowSmallWaveform), nameof(ShowPresence), nameof(ShowBigWaveform),
        nameof(IsDisplayFace), nameof(IsDisplayEye), nameof(IsDisplayOrb), nameof(IsDisplayRing), nameof(IsDisplayWaveform))]
    public partial string VoiceDisplay { get; set; } = VoiceDisplays.Default;

    /// <summary>The colour of Œil, Orbe and Anneau (<see cref="VoiceDisplayColors"/>). Belongs to each person (remembered).</summary>
    [ObservableProperty]
    public partial string VoiceDisplayColor { get; set; } = VoiceDisplayColors.Auto;

    /// <summary>The 3D head is the chosen display. Setting it keeps the old « Visage animé » option working: on chooses the
    /// head, off chooses the waveform.</summary>
    public bool FaceEnabled
    {
        get => VoiceDisplay == VoiceDisplays.Face;
        set => VoiceDisplay = VoiceDisplays.ForFaceOption(value);
    }

    /// <summary>With the face on, a small microphone waveform under it while recording or while speech is detected.</summary>
    public bool ShowSmallWaveform => FaceEnabled && (IsRecording || VadState == VadState.Speech);

    /// <summary>The record card shows Œil, Orbe or Anneau.</summary>
    public bool ShowPresence => VoiceDisplays.UsesColor(VoiceDisplay);

    /// <summary>The record card shows the big level waveform.</summary>
    public bool ShowBigWaveform => VoiceDisplay == VoiceDisplays.Waveform;

    /// <summary>The style tiles of « Affichage de la voix » and the colour swatches.</summary>
    public IReadOnlyList<VoiceDisplayOption> VoiceDisplayChoices => VoiceDisplays.All;
    public IReadOnlyList<DisplayColorChoice> VoiceDisplayColorChoices { get; } = DisplayColorChoice.All;

    public bool IsDisplayFace { get => VoiceDisplay == VoiceDisplays.Face; set { if (value) VoiceDisplay = VoiceDisplays.Face; } }
    public bool IsDisplayEye { get => VoiceDisplay == VoiceDisplays.Eye; set { if (value) VoiceDisplay = VoiceDisplays.Eye; } }
    public bool IsDisplayOrb { get => VoiceDisplay == VoiceDisplays.Orb; set { if (value) VoiceDisplay = VoiceDisplays.Orb; } }
    public bool IsDisplayRing { get => VoiceDisplay == VoiceDisplays.Ring; set { if (value) VoiceDisplay = VoiceDisplays.Ring; } }
    public bool IsDisplayWaveform { get => VoiceDisplay == VoiceDisplays.Waveform; set { if (value) VoiceDisplay = VoiceDisplays.Waveform; } }

    /// <summary>The audio output, whose mouth frames and clock the face reads.</summary>
    public PlaybackEngine Playback => _playback;

    public const string FemaleHead = "female";
    public const string MaleHead = "male";

    /// <summary>The chosen VRM avatar file, or null for the built-in head (remembered).</summary>
    private string? _faceModelPath;
    /// <summary>Which built-in head: <see cref="FemaleHead"/> or <see cref="MaleHead"/> (remembered).</summary>
    private string _builtInHead = MaleHead;
    /// <summary>The model on screen is the built-in head of <see cref="_builtInHead"/>.</summary>
    private bool _showingBuiltIn;

    public static string BuiltInFaceLabelFor(string head) => head == MaleHead ? "Tête intégrée (homme)" : "Tête intégrée (femme)";
    private int _faceLoadId;

    /// <summary>The 3D model the face shows; the previous one stays until a new one has loaded.</summary>
    [ObservableProperty]
    public partial FaceModel? FaceModel { get; set; }

    /// <summary>Which model is used, for Réglages: « Tête intégrée (femme) » or « (homme) », or the avatar's « title — author » (its file name
    /// when it has no title).</summary>
    [ObservableProperty]
    public partial string FaceModelLabel { get; set; } = BuiltInFaceLabelFor(MaleHead);

    /// <summary>An avatar file is in use.</summary>
    public bool UsingAvatar => _faceModelPath is not null;

    private void SetFaceModelPath(string? path)
    {
        _faceModelPath = path;
        OnPropertyChanged(nameof(UsingAvatar));
    }

    public static string BuiltInFacePath(string head) =>
        Path.Combine(AppContext.BaseDirectory, "assets", "face", head == MaleHead ? "head-male.glb" : "head-female.glb");

    /// <summary>"Choisir un fichier VRM…": picks an avatar file and loads it in place of the current model.</summary>
    [RelayCommand]
    private async Task ChooseFaceModel()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choisir un avatar VRM",
            Filter = "Avatar VRM (*.vrm)|*.vrm|Tous les fichiers (*.*)|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() != true) return;
        await LoadFaceModelAsync(dialog.FileName);
    }

    /// <summary>"Femme" / "Homme": the built-in head of that kind, in place of an avatar or the other head.</summary>
    [RelayCommand]
    private async Task UseBuiltInFaceModel(string? head)
    {
        _builtInHead = head == MaleHead ? MaleHead : FemaleHead;
        await LoadFaceModelAsync(null);
    }

    /// <summary>The model in use, for the control point: "female", "male", or the avatar file's path.</summary>
    internal string FaceModelId => _faceModelPath ?? _builtInHead;

    /// <summary>The local control point's face_model: "female" / "male" or a file path. Loads it, and only once it has
    /// loaded puts it in place; a file that cannot be used changes nothing and returns its reason.</summary>
    internal async Task<string?> TrySetFaceModelAsync(string spec)
    {
        var head = _builtInHead;
        string? path = null;
        if (string.Equals(spec, FemaleHead, StringComparison.OrdinalIgnoreCase)) head = FemaleHead;
        else if (string.Equals(spec, MaleHead, StringComparison.OrdinalIgnoreCase)) head = MaleHead;
        else
        {
            try
            {
                path = Path.GetFullPath(spec);
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return $"face_model \"{spec}\" is not a valid path.";
            }
        }
        var id = ++_faceLoadId;
        try
        {
            var model = await Task.Run(() => ModelLoader.Load(path ?? BuiltInFacePath(head), WpfTextureDecoder.Instance));
            if (id != _faceLoadId) return null;
            _builtInHead = head;
            ShowFaceModel(model, path, head);
            return null;
        }
        catch (ModelLoadException e)
        {
            return path is null ? $"La tête intégrée ne peut pas être chargée : {e.Message}" : e.UserMessage;
        }
    }

    private void ShowFaceModel(FaceModel model, string? path, string head)
    {
        SetFaceModelPath(path);
        FaceModel = model;
        _showingBuiltIn = path is null;
        FaceModelLabel = path is null ? BuiltInFaceLabelFor(head) : ModelLoader.DisplayName(model) ?? Path.GetFileNameWithoutExtension(path);
        Trace.WriteLine($"[face3d] model: {FaceModelLabel} ({model.Kind}, {model.VertexCount} vertices)");
        QueueSave();
    }

    /// <summary>Loads a face model off the UI thread. A file that cannot be used shows its reason, is forgotten, and
    /// the built-in head is used instead.</summary>
    private async Task LoadFaceModelAsync(string? path)
    {
        var id = ++_faceLoadId;
        var head = _builtInHead;
        try
        {
            var model = await Task.Run(() => ModelLoader.Load(path ?? BuiltInFacePath(head), WpfTextureDecoder.Instance));
            if (id != _faceLoadId) return;
            ShowFaceModel(model, path, head);
        }
        catch (ModelLoadException e)
        {
            if (id != _faceLoadId) return;
            if (path is null)
            {
                Error = $"La tête intégrée ne peut pas être chargée : {e.Message}";
                Trace.WriteLine($"[face3d] built-in head: {e.Message} ({BuiltInFacePath(head)})");
                return;
            }
            Error = e.UserMessage;
            Trace.WriteLine($"[face3d] {e.UserMessage} ({path})");
            SetFaceModelPath(null);
            QueueSave();
            if (FaceModel is null || !_showingBuiltIn) await LoadFaceModelAsync(null);
        }
    }

    /// <summary>The turn the 3D head eases toward (degrees), set by the mouse and keys in the view or by an agent.
    /// Not remembered.</summary>
    [ObservableProperty]
    public partial double HeadYaw { get; set; }

    [ObservableProperty]
    public partial double HeadPitch { get; set; }

    /// <summary>The local control point's turn_head: an angle left out stays; the yaw goes the shortest way round.</summary>
    internal void TurnHead(double? yaw, double? pitch, bool reset)
    {
        if (reset)
        {
            HeadYaw = Math.Round(HeadYaw / 360) * 360;
            HeadPitch = 0;
            return;
        }
        if (yaw is { } y) HeadYaw += WrapDegrees(y - HeadYaw);
        if (pitch is { } p) HeadPitch = Math.Clamp(p, -ModelTurn.MaxPitchDegrees, ModelTurn.MaxPitchDegrees);
    }

    /// <summary>An angle brought into (-180, 180].</summary>
    internal static double WrapDegrees(double a)
    {
        a -= Math.Round(a / 360) * 360;
        return a <= -180 ? a + 360 : a;
    }

    public string CurrentConversationTitle => _library.Current.Title;
    public string CurrentConversationId => _library.Current.Id;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SomethingToStop), nameof(ReplayAllLabel))]
    public partial bool IsReplaying { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ReplayAllLabel))]
    public partial bool IsReplayingAll { get; set; }

    /// <summary>Play buttons can be used: no answer being made or read aloud, no recording.</summary>
    public bool CanReplay => !IsProcessing && !IsSpeaking && !IsRecording;
    public bool HasReplayableAudio => Exchanges.Any(e => e.HasAudio);
    public string ReplayAllLabel => IsReplayingAll ? "■ Arrêter" : "▶ Tout lire";

    /// <summary>The entry being replayed changed (the window scrolls it into view).</summary>
    public event Action<ExchangeViewModel>? PlayingEntryChanged;
    public ObservableCollection<VoiceOption> Voices { get; } = [];
    public IReadOnlyList<ChunkingOption> ChunkingOptions { get; } = [.. TtsChunking.All.Select(c => new ChunkingOption(c.Id, c.Label, c.Help))];
    public IReadOnlyList<ReactivityOption> ReactivityOptions { get; } = [.. Reactif.All.Select(c => new ReactivityOption(c.Id, c.Label, c.Help))];

    // ---- Observable state ---------------------------------------------------------------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsAnswerMode), nameof(IsTranscribeMode), nameof(StatusText), nameof(ShowSpeakOptions), nameof(ShowWebSearchOption))]
    public partial PipelineMode Mode { get; set; } = PipelineMode.Answer; // the app starts ready to answer

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SomethingToStop), nameof(StatusText), nameof(ModeEnabled), nameof(RecordButtonLabel), nameof(RecordButtonActive), nameof(RecordButtonTooltip), nameof(WaveformActive), nameof(CanReplay), nameof(ShowSmallWaveform))]
    public partial bool IsRecording { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SomethingToStop), nameof(StatusText), nameof(ModeEnabled), nameof(RecordButtonEnabled), nameof(ShowStreaming), nameof(CanReplay))]
    public partial bool IsProcessing { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(SomethingToStop), nameof(CanReplay), nameof(ShowPauseButton))]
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

    /// <summary>« Lire les pages web »: a confirmed search opens the result pages in a headless browser and the
    /// answer is made from them (relay and web search only; needs Edge or Chrome).</summary>
    [ObservableProperty]
    public partial bool BrowsePages { get; set; } = true;

    /// <summary>« Recherche automatique »: a search Gemma decides on runs at once, without asking « oui / non » (needs
    /// web search and relay). Off: the search is proposed and waits for the reply.</summary>
    [ObservableProperty]
    public partial bool AutoSearch { get; set; } = true;

    /// <summary>« Transcription Whisper »: Whisper (WHISPER_MODEL, large-v3-turbo by default) writes the transcript (Transcrire) and the question (Répondre)
    /// instead of Gemma. Remembered even without a Whisper server; Gemma transcribes then.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(TranscriberId), nameof(StatusText))]
    public partial bool UseWhisper { get; set; } = true;

    /// <summary>WHISPER_URL is set (the option can take effect).</summary>
    public bool WhisperAvailable { get; }

    /// <summary>The relay model's recent time to first token (ms), measured on real answers.</summary>
    public double? RelayStartMs => _pipeline.RelayStartMs;

    /// <summary>Whether the next relay answer opens its continuation early.</summary>
    public bool WillSpeculate => _pipeline.WillSpeculate;

    /// <summary>The engine that will transcribe the next recording: "whisper" or "gemma".</summary>
    public string TranscriberId => UseWhisper && WhisperAvailable ? Transcribers.Whisper : Transcribers.Gemma;

    public string WhisperTooltip => WhisperAvailable
        ? "Whisper large-v3-turbo (faster-whisper) transcrit l'enregistrement au lieu de Gemma : en Transcrire, et pour la question en Répondre (Gemma écrit toujours la réponse). Décoché : Gemma transcrit, comme avant."
        : "Whisper indisponible : WHISPER_URL n'est pas défini dans .env (voir deploy/whisper). Gemma transcrit.";

    /// <summary>« Afficher la page web »: the panel (bottom-left) showing the page being read, live.</summary>
    [ObservableProperty]
    public partial bool ShowWebView { get; set; } = true;

    /// <summary>The web view panel: the page the headless browser is reading.</summary>
    public WebViewViewModel WebView { get; }

    /// <summary>The × of the web view panel: hidden until the next question.</summary>
    [RelayCommand]
    private void HideWebView() => WebView.Hide();

    /// <summary>The headless browser started (checked once in the background at startup).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BrowseTooltip))]
    public partial bool BrowserAvailable { get; set; }

    /// <summary>Why browsing is unavailable, or "" (shown in the option's tooltip).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BrowseTooltip))]
    public partial string BrowserStatus { get; set; } = "Vérification du navigateur…";

    public string BrowseTooltip => BrowserAvailable
        ? "Après une recherche (ou quand tu nommes un site), l'assistant ouvre les pages dans un Edge invisible, lit leur texte, regarde une capture et peut suivre quelques liens (horaires, prix…). Session privée, rien n'est gardé ; jamais de clic, de formulaire ni de téléchargement. Ajoute 2 à 8 s."
        : $"Lecture des pages indisponible : {BrowserStatus}";

    private readonly PersonalAssistant.VoiceChat.Browser.PlaywrightPageBrowser _pageBrowser;

    private async Task CheckBrowserAsync()
    {
        string? reason;
        if (!Settings.WebSearchConfigured) reason = "la recherche web n'est pas configurée (WEB_SEARCH_TOOL)";
        else if (Settings.BrowseMaxPages <= 0) reason = "BROWSE_MAX_PAGES vaut 0";
        else reason = await Task.Run(() => _pageBrowser.CheckAsync(CancellationToken.None));
        Post(() =>
        {
            BrowserAvailable = reason is null;
            BrowserStatus = reason ?? "";
            AppLog.Write(reason is null ? $"browser: {Settings.BrowserChannel} ready" : $"browser unavailable: {reason}");
        });
    }

    /// <summary>« Carnets NotebookLM »: a question that refers to the user's notebooks is answered from NotebookLM (relay only).</summary>
    [ObservableProperty]
    public partial bool Notebooks { get; set; } = true;

    /// <summary>The proxy gave at least one notebook.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NotebooksTooltip))]
    public partial bool NotebooksAvailable { get; set; }

    /// <summary>Why notebook answers are unavailable, or "" (shown in the option's tooltip).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(NotebooksTooltip))]
    public partial string NotebooksStatus { get; set; } = "Lecture de la liste des carnets…";

    /// <summary>The notebook titles known now.</summary>
    public IReadOnlyList<string> NotebookTitles => _notebookCatalog is null ? [] : [.. _notebookCatalog.Current.Select(n => n.Title)];

    public string NotebooksTooltip => NotebooksAvailable
        ? $"Quand ta question parle de tes carnets (« Qu'est-ce que dit mon carnet sur… », « Regarde dans mes carnets… »), l'assistant interroge NotebookLM et te répond à partir de ses sources. Il le dit tout de suite ; la réponse prend 25 à 90 s. Carnets : {string.Join(", ", NotebookTitles)}."
        : $"Carnets NotebookLM indisponibles : {NotebooksStatus}";

    /// <summary>A question about the notebooks waiting for the user to say which notebook.</summary>
    internal string? PendingNotebookQuestion => _pendingNotebook?.Question;

    /// <summary>A « 📓 Carnet » or « 📓 Carnet créé » line clicked: its notebook opens in Chrome (else the default browser).</summary>
    [RelayCommand]
    private void OpenNotebook(NotebookLine? line)
    {
        if (line is not null) OpenNotebookLine(line);
    }

    /// <summary>Opens a notebook line's NotebookLM page; null when it has no usable address.</summary>
    internal (string Address, bool Chrome)? OpenNotebookLine(NotebookLine line)
    {
        try
        {
            var opened = _notebookOpener.Open(line.NotebookId, line.Url);
            AppLog.Write(opened is { } o ? $"notebook opened: \"{line.Title}\" {o.Address} ({(o.Chrome ? "Chrome" : "default browser")})" : $"notebook not opened: \"{line.Title}\" has no address");
            return opened;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLog.Write($"notebook not opened: {e.Message}");
            Error = $"Impossible d'ouvrir le carnet : {e.Message}";
            return null;
        }
    }

    /// <summary>The notebooks an agent can open: those on the current conversation's answers (asked or created), then
    /// those the proxy lists.</summary>
    private IEnumerable<NotebookLine> KnownNotebooks() =>
        StreamingSearches.NotebookLines
            .Concat(Exchanges.SelectMany(x => x.Searches.NotebookLines))
            .Where(l => l.CanOpen)
            .Concat((_notebookCatalog?.Current ?? []).Select(n => new NotebookLine(NotebookLine.Asked, n.Title, n.Id)));

    internal IReadOnlyList<string> KnownNotebookTitles() => [.. KnownNotebooks().Select(l => l.Title).Distinct()];

    /// <summary>A known notebook by id, else exact title, else title ignoring case and accents.</summary>
    internal NotebookLine? FindNotebook(string idOrTitle)
    {
        var key = idOrTitle.Trim();
        var known = KnownNotebooks().ToList();
        return known.FirstOrDefault(l => l.NotebookId == key)
            ?? known.FirstOrDefault(l => l.Title == key)
            ?? known.FirstOrDefault(l => string.Compare(l.Title, key, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) == 0);
    }

    private void UpdateNotebooks()
    {
        if (_notebookCatalog is null) return;
        var available = _notebookCatalog.Available;
        var status = _notebookCatalog.UnavailableReason ?? "";
        if (available != NotebooksAvailable || status != NotebooksStatus)
            AppLog.Write(available ? $"notebooks: {_notebookCatalog.Current.Count} ({string.Join(", ", NotebookTitles)})" : $"notebooks unavailable: {status}");
        NotebooksAvailable = available;
        NotebooksStatus = status;
        OnPropertyChanged(nameof(NotebookTitles));
        OnPropertyChanged(nameof(NotebooksTooltip));
    }

    /// <summary>« Citer la mémoire »: answers ask the LiteLLM proxy to tag the long-term memories (Mem0) it gives the
    /// model, and the model to cite them ([M1]). The memories are listed under each answer either way.</summary>
    [ObservableProperty]
    public partial bool CiteMemory { get; set; } = true;

    /// <summary>« Accusé de réception »: a short spoken reaction (« Mm. », « Alors… ») plays the moment a hands-free
    /// question is submitted, before the answer's first word.</summary>
    [ObservableProperty]
    public partial bool AcknowledgeEnabled { get; set; } = true;

    /// <summary>« Réduire dans la zone de notification »: minimizing or closing the window hides it to the notification area
    /// and the assistant keeps running (default on). Off: minimizing leaves a taskbar button and closing quits.</summary>
    [ObservableProperty]
    public partial bool MinimizeToTray { get; set; } = true;

    /// <summary>The window is shown (false while it is hidden in the notification area). Set by the window.</summary>
    [ObservableProperty]
    public partial bool WindowVisible { get; set; } = true;

    private bool _trayNoticeShown;

    /// <summary>True once the notice « l'assistant reste actif dans la zone de notification » was shown.</summary>
    public bool TrayNoticeShown => _trayNoticeShown;

    /// <summary>Remembers that the notice was shown, so it comes only once.</summary>
    public void MarkTrayNoticeShown()
    {
        _trayNoticeShown = true;
        QueueSave();
    }

    /// <summary>The window is to be shown / hidden to the notification area / the app to quit: raised for the App, which
    /// owns the window, the notification-area icon and the shutdown.</summary>
    public event Action? ShowWindowRequested;
    public event Action? HideWindowRequested;
    public event Action? QuitRequested;
    /// <summary>« Redémarrer » (Serveur): the app starts a new copy and quits, so saved settings apply.</summary>
    /// <summary>A restart: true to start over as opening the app does (with the greeting).</summary>
    public event Action<bool>? RestartRequested;

    [RelayCommand]
    private void ShowWindow() => ShowWindowRequested?.Invoke();

    [RelayCommand]
    private void HideWindow() => HideWindowRequested?.Invoke();

    [RelayCommand]
    private void Quit() => QuitRequested?.Invoke();

    /// <summary>"Conversation": Répondre answers are made with the earlier turns of the current conversation.</summary>
    [ObservableProperty]
    public partial bool ConversationEnabled { get; set; }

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

    [ObservableProperty, NotifyPropertyChangedFor(nameof(EnrollCounter), nameof(EnrollSentence), nameof(EnrollSentenceItems))]
    public partial int EnrollStep { get; set; }

    /// <summary>One of the three sentences, as the enrolment panel lists them: done, the one to read now, or still to come.</summary>
    public sealed record EnrollSentenceItem(int Number, string Text, bool Done, bool Current)
    {
        public string Mark => Done ? "✓" : Current ? "▶" : $"{Number}.";
    }

    /// <summary>All three sentences, so the person sees what is coming; the current one stands out.</summary>
    public IReadOnlyList<EnrollSentenceItem> EnrollSentenceItems =>
        [.. EnrollSentences.Select((text, i) => new EnrollSentenceItem(i + 1, text, i < EnrollStep, i == EnrollStep))];

    /// <summary>While an enrolment sentence is recorded: checks four times a second whether it is finished.</summary>
    private DispatcherTimer? _enrollWatch;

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

    [ObservableProperty, NotifyPropertyChangedFor(nameof(StatusText), nameof(WaveformActive), nameof(IsSpeechDetected), nameof(IsListeningIdle), nameof(ShowSmallWaveform),
        nameof(RecordButtonLabel), nameof(RecordButtonTooltip))]
    public partial VadState VadState { get; set; }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ChunkingHelp), nameof(ReactivityHelp))]
    public partial string TtsChunkingId { get; set; } = TtsChunking.Sentences;

    /// <summary>« Réactivité »: rapide / equilibre / qualite (<see cref="Reactif"/>).</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ReactivityHelp), nameof(IsRapide), nameof(IsEquilibre), nameof(IsQualite))]
    public partial string ReactivityId { get; set; } = Reactif.Equilibre;

    /// <summary>Where the voice list is read from: <c>VOICE_STUDIO_VOICES_URL</c>, or what an agent set with
    /// <c>voices_url</c>. Speech itself goes through the LiteLLM endpoint.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConfigSummary))]
    public partial string VoicesUrl { get; set; } = "";

    /// <summary>The segmented « Réactivité » control: each button sets the id, and reading it keeps them exclusive.</summary>
    public bool IsRapide
    {
        get => ReactivityId == Reactif.Rapide;
        set { if (value) ReactivityId = Reactif.Rapide; }
    }

    public bool IsEquilibre
    {
        get => ReactivityId == Reactif.Equilibre;
        set { if (value) ReactivityId = Reactif.Equilibre; }
    }

    public bool IsQualite
    {
        get => ReactivityId == Reactif.Qualite;
        set { if (value) ReactivityId = Reactif.Qualite; }
    }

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
    public bool SomethingToStop => IsSpeaking || IsProcessing || IsRecording || Listening || IsReplaying;
    public bool HasError => !string.IsNullOrEmpty(Error);
    public bool HasSettingsErrors => !string.IsNullOrEmpty(SettingsErrors);
    public bool HasVoicesError => !string.IsNullOrEmpty(VoicesError);
    public bool VoicesEnabled => !(HasVoicesError && Voices.Count == 0);
    public bool ShowLivePreview => IsRecording && LiveText.Length > 0;
    public bool ShowStreaming => IsProcessing && (StreamingText.Length > 0 || StreamingQuestion.Length > 0);
    public bool HasStreamingQuestion => StreamingQuestion.Length > 0;
    public bool WaveformActive => IsRecording || VadState != VadState.Off;
    public bool IsSpeechDetected => VadState == VadState.Speech;
    /// <summary>Hands-free listening with no speech detected (blue button).</summary>
    public bool IsListeningIdle => VadState == VadState.Listening;
    public bool RecordButtonEnabled => !(IsProcessing && !HandsFree);
    public bool RecordButtonActive => IsRecording || Listening;
    /// <summary>Hands-free listening while speech is detected: the round button sends what was said now (« Envoyer »)
    /// instead of stopping the listening, which discarded it (2026-11-29).</summary>
    public bool CanEndTurnNow => HandsFree && Listening && VadState == VadState.Speech;
    public string RecordButtonLabel => CanEndTurnNow ? "Envoyer" : IsRecording || Listening ? "Arrêter" : HandsFree ? "Écouter" : "Enregistrer";
    public string RecordButtonTooltip => HandsFree
        ? CanEndTurnNow ? "Envoyer maintenant ce que tu viens de dire, sans attendre la pause"
        : Listening ? "Arrêter l'écoute" : "Écouter : commencer l'écoute mains libres"
        : IsRecording ? "Arrêter et envoyer" : "Enregistrer";
    public string DurationText => $"{Duration / 60:00}:{Duration % 60:00}";
    public string ChunkingHelp => TtsChunking.All.FirstOrDefault(c => c.Id == TtsChunkingId).Help ?? "";
    public string ReactivityHelp => Reactif.All.FirstOrDefault(c => c.Id == ReactivityId).Help ?? "";
    public string LiveLabel => $"Live transcription (every {LiveIntervalMs / 1000}s while recording)";

    public string StatusText =>
        VadState == VadState.Speech ? "Je t'écoute…"
        : IsProcessing ? (TranscriberId == Transcribers.Whisper ? "Transcribing with Whisper…" : "Transcribing with Gemma 4…")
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
        $"Voix (synthèse) : {Settings.LiteLlmBaseUrl}/audio/speech\n" +
        $"Liste des voix : {VoicesUrl}\n" +
        $"Contrôle IA : {ControlStatus}";

    // ---- Serveur: every .env setting, editable; saved to settings.env, applied at the next start ----

    private readonly ServerSettingsEditor _serverEditor;
    private bool _loadingServerSettings;

    /// <summary>The settings of the « Serveur » view, grouped by <see cref="ServerSettingViewModel.Group"/>.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ServerSettingViewModel> ServerSettings { get; } = [];

    /// <summary>The « Assistant » view's own settings (same editor, same save): who it is, and what it says by itself.</summary>
    public System.Collections.ObjectModel.ObservableCollection<ServerSettingViewModel> AssistantIdentitySettings { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<ServerSettingViewModel> AssistantPhraseSettings { get; } = [];
    public System.Collections.ObjectModel.ObservableCollection<ServerSettingViewModel> AssistantNudgeSettings { get; } = [];

    /// <summary>Every editable setting, whichever view shows it.</summary>
    private IEnumerable<ServerSettingViewModel> AllServerSettings => ServerSettings.Concat(AssistantIdentitySettings).Concat(AssistantPhraseSettings).Concat(AssistantNudgeSettings);

    /// <summary>Why the last « Enregistrer » was refused (one problem per line), empty otherwise.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasServerSettingsErrors))]
    public partial string ServerSettingsErrors { get; private set; } = "";
    public bool HasServerSettingsErrors => ServerSettingsErrors.Length > 0;

    /// <summary>Saved settings wait for a restart to apply (the banner with « Redémarrer »).</summary>
    [ObservableProperty]
    public partial bool RestartNeeded { get; private set; }

    /// <summary>Some setting is edited and not saved (« Enregistrer » / « Annuler » are enabled).</summary>
    public bool HasServerEdits => AllServerSettings.Any(s => s.IsModified);

    public string ServerOverridesPath => _serverEditor.OverridesPath;

    /// <summary>Reads the settings again (opening the view, after a save, « Annuler »).</summary>
    private void RefreshServerSettings()
    {
        _loadingServerSettings = true;
        ServerSettings.Clear();
        AssistantIdentitySettings.Clear();
        AssistantPhraseSettings.Clear();
        AssistantNudgeSettings.Clear();
        foreach (var s in _serverEditor.List())
        {
            var list = s.Info.Group switch
            {
                SettingsCatalog.AssistantIdentity => AssistantIdentitySettings,
                SettingsCatalog.AssistantPhrases => AssistantPhraseSettings,
                SettingsCatalog.AssistantNudges => AssistantNudgeSettings,
                _ => ServerSettings,
            };
            list.Add(new ServerSettingViewModel(s, this));
        }
        _loadingServerSettings = false;
        RestartNeeded = AllServerSettings.Any(s => s.PendingRestart);
        OnPropertyChanged(nameof(HasServerEdits));
    }

    internal void ServerSettingEdited()
    {
        if (_loadingServerSettings) return;
        OnPropertyChanged(nameof(HasServerEdits));
    }

    /// <summary>The settings as an agent reads them: secrets only say whether they are set.</summary>
    internal IReadOnlyList<ServerSetting> ListServerSettings() => _serverEditor.List();

    /// <summary>Saves <paramref name="changes"/> (null = back to .env or the default) with the startup rules; returns the
    /// problems, empty when saved. The window's « Enregistrer » and an agent's set_server_settings. Only the window's own
    /// saves (<paramref name="fromWindow"/>) show their problems in the Serveur view: an agent gets them in its reply.</summary>
    internal IReadOnlyList<string> SaveServerSettings(IReadOnlyDictionary<string, string?> changes, bool fromWindow = true)
    {
        var errors = _serverEditor.Save(changes);
        if (fromWindow) ServerSettingsErrors = string.Join(Environment.NewLine, errors);
        if (errors.Count > 0)
        {
            AppLog.Write($"server settings refused: {string.Join(" | ", errors)}");
            return errors;
        }
        AppLog.Write($"server settings saved to {_serverEditor.OverridesPath}: {string.Join(", ", changes.Keys)}");
        // Edits still typed in the window and not part of this save stay as they are.
        var typed = AllServerSettings.Where(s => s.IsModified && !changes.ContainsKey(s.Key)).ToDictionary(s => s.Key, s => s.Value);
        RefreshServerSettings();
        foreach (var s in AllServerSettings) if (typed.TryGetValue(s.Key, out var v)) s.Value = v;
        Report("server_settings_saved", new { keys = changes.Keys.ToArray(), restart_needed = RestartNeeded });
        return [];
    }

    /// <summary>« Enregistrer » in the Serveur view: every edited setting at once.</summary>
    [RelayCommand]
    private void SaveServerEdits()
    {
        var changes = AllServerSettings.Where(s => s.IsModified).ToDictionary(s => s.Key, s => (string?)s.Value);
        if (changes.Count > 0) SaveServerSettings(changes);
    }

    /// <summary>« Annuler »: drops the edits not saved.</summary>
    [RelayCommand]
    private void CancelServerEdits()
    {
        ServerSettingsErrors = "";
        RefreshServerSettings();
    }

    internal void ResetServerSetting(ServerSettingViewModel setting) =>
        SaveServerSettings(new Dictionary<string, string?> { [setting.Key] = null });

    /// <summary>« Redémarrer »: a new copy starts and this one quits, so the saved settings apply.</summary>
    [RelayCommand]
    private void Restart() => RequestRestart(greet: false);

    /// <summary>« Redémarrer l'application » (Outils): starts over as opening the app does: « Invité », the greeting, and
    /// the first spoken question recognises the speaker again.</summary>
    [RelayCommand]
    private void RestartFresh() => RequestRestart(greet: true);

    internal void RequestRestart(bool greet)
    {
        AppLog.Write(greet ? "restart requested (fresh start)" : "restart requested");
        RestartRequested?.Invoke(greet);
    }

    /// <summary>The local control point: its address, or why it is not running.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ConfigSummary))]
    public partial string ControlStatus { get; set; } = "désactivé (CONTROL_MCP_ENABLED)";

    /// <summary>The control server bound its port (set by App once it starts). The « Point de contrôle » check reads it.</summary>
    public bool ControlPortUp { get; set; }

    /// <summary>The search Gemma proposed, waiting for « oui » or « non » (local control point).</summary>
    internal string? PendingSearchQuery => _pendingSearch?.Query;

    internal int ConversationTurns => _conversation.Count;

    partial void OnVadStateChanged(VadState value)
    {
        if (value == VadState.Speech) NoteHeard(byUser: true); // any speech starts the relance count again
        Report("listening", new { state = value switch { VadState.Speech => "speech", VadState.Listening => "listening", _ => "off" } });
    }

    partial void OnErrorChanged(string? value)
    {
        if (!string.IsNullOrEmpty(value)) Report("error", new { message = value });
    }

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
    partial void OnVoicesUrlChanged(string value)
    {
        _voiceStudio.VoicesUrl = value;
        QueueSave();
    }

    partial void OnReactivityIdChanged(string value)
    {
        _pipeline.Reactivity = value;
        if (_vad is { } vad) ApplyPauses(vad, value);
        QueueSave();
    }

    /// <summary>The end-of-speech pauses of « Réactivité »: Rapide ends a sentence-like ending sooner
    /// (VAD_PAUSE_RAPIDE_MS) and keeps a shorter long pause (VAD_PAUSE_NORMAL_MS); Équilibré and Qualité keep
    /// today's 900 ms (Équilibré's short pause is VAD_PAUSE_EQUILIBRE_MS, also 900 by default).</summary>
    private void ApplyPauses(VoiceActivityDetector vad, string? reactivity = null)
    {
        switch (reactivity ?? ReactivityId)
        {
            case Reactif.Rapide:
                vad.ShortPauseMs = Settings.VadPauseRapideMs;
                vad.LongPauseMs = Settings.VadPauseNormalMs;
                break;
            case Reactif.Equilibre:
                vad.ShortPauseMs = Settings.VadPauseEquilibreMs;
                vad.LongPauseMs = VoiceActivityDetector.EndSilenceMs;
                break;
            default:
                vad.ShortPauseMs = vad.LongPauseMs = VoiceActivityDetector.EndSilenceMs;
                break;
        }
    }
    partial void OnExpressiveChanged(bool value) => QueueSave();
    partial void OnRelayChanged(bool value) => QueueSave();
    partial void OnWebSearchChanged(bool value) => QueueSave();
    partial void OnCiteMemoryChanged(bool value) => QueueSave();
    partial void OnMinimizeToTrayChanged(bool value) => QueueSave();
    partial void OnAcknowledgeEnabledChanged(bool value)
    {
        QueueSave();
        if (value) WarmUp(); // the clips for the current voice
    }
    partial void OnBrowsePagesChanged(bool value) => QueueSave();
    partial void OnAutoSearchChanged(bool value) => QueueSave();
    partial void OnNotebooksChanged(bool value) => QueueSave();
    partial void OnUseWhisperChanged(bool value) => QueueSave();

    partial void OnShowWebViewChanged(bool value)
    {
        WebView.Enabled = value;
        QueueSave();
    }

    /// <summary>The saved conversations, the most recently used first (local control point).</summary>
    internal IReadOnlyList<ConversationSummary> ConversationSummaries => _library.Items;

    // Turning the option off keeps the conversation: answers made meanwhile neither use nor add turns.
    partial void OnConversationEnabledChanged(bool value) => QueueSave();

    partial void OnVoiceDisplayChanged(string value)
    {
        // Every style but the waveform needs the voice's mouth analysis; only the head needs its model.
        _playback.SetFace(VoiceDisplays.UsesMouthAnalysis(value));
        if (value == VoiceDisplays.Face && FaceModel is null && _initialized) _ = LoadFaceModelAsync(_faceModelPath);
        QueueSave();
    }

    partial void OnVoiceDisplayColorChanged(string value) => QueueSave();

    partial void OnListPaneWidthChanged(double value) => QueueSave();
    partial void OnWebViewHeightChanged(double value) => QueueSave();

    /// <summary>"Nouvelle conversation": a new empty conversation becomes current; the earlier one stays
    /// saved. The voice and any answer in progress go on; that answer goes to the conversation it was asked in.</summary>
    [RelayCommand]
    private void NewConversation()
    {
        _replay.Stop();
        _library.StartNew();
        _previousSpeakerId = null; // the next known speaker is greeted again
        ShowCurrentConversation();
    }

    /// <summary>Clicking a conversation in the list: it becomes current, with its entries and turns.
    /// Refused while a recording or an answer is in progress, as the mode selector is.</summary>
    internal void OpenConversation(ConversationItemViewModel item) => OpenConversationById(item.Id);

    /// <summary>Opens a saved conversation by its id (the list, or the control point). False when refused or not opened.</summary>
    internal bool OpenConversationById(string id)
    {
        if (!ModeEnabled) return false;
        if (id == _library.Current.Id) return true;
        _replay.Stop();
        if (!_library.Open(id))
        {
            Error = "Cette conversation n'a pas pu être ouverte.";
            return false;
        }
        _previousSpeakerId = null;
        ShowCurrentConversation();
        AppLog.Write($"conversation opened: {id} ({_library.Current.Entries.Count} entries, {_conversation.Count} turns)");
        Report("conversation_opened", new { id });
        return true;
    }

    /// <summary>The conversation has a recording, an answer or a replay in progress: it cannot be deleted.</summary>
    internal bool ConversationInUse(string id) =>
        _library.HasAnswerInProgress(id) || (id == _library.Current.Id && (IsRecording || IsReplaying));

    /// <summary>"Supprimer" on a conversation: asks, then removes it and its audio from disk. Refused while
    /// it has a recording, an answer or a replay in progress.</summary>
    internal async Task DeleteConversationAsync(ConversationItemViewModel item)
    {
        if (ConversationInUse(item.Id))
        {
            Error = "Cette conversation est en cours d'utilisation : attends la fin de la réponse, de l'enregistrement ou de la lecture.";
            return;
        }
        var answer = System.Windows.MessageBox.Show(
            $"Supprimer la conversation « {item.Title} » ? Ses échanges et leurs enregistrements audio seront effacés du disque.",
            "Supprimer la conversation", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question,
            System.Windows.MessageBoxResult.No);
        if (answer != System.Windows.MessageBoxResult.Yes) return;
        if (!await DeleteConversationByIdAsync(item.Id)) Error = "La conversation a été retirée de la liste, mais ses fichiers n'ont pas pu être effacés.";
    }

    /// <summary>Removes a conversation and its audio, without asking (the window asks first; an agent confirms). False
    /// when its files could not be erased.</summary>
    internal async Task<bool> DeleteConversationByIdAsync(string id)
    {
        var isCurrent = id == _library.Current.Id;
        if (isCurrent) _previousSpeakerId = null;
        var deleting = _library.DeleteAsync(id);
        if (isCurrent) ShowCurrentConversation();
        AppLog.Write($"conversation deleted: {id}");
        Report("conversation_deleted", new { id });
        return await deleting;
    }

    /// <summary>Some conversation has a recording, an answer or a replay in progress: « Tout supprimer » is refused.</summary>
    internal bool AnyConversationInUse => _library.AnyAnswerInProgress || IsRecording || IsReplaying;

    /// <summary>« Tout supprimer »: asks, then removes every conversation and its audio from disk. Refused while a
    /// recording, an answer or a replay is in progress.</summary>
    [RelayCommand]
    private async Task DeleteAllConversationsAsync()
    {
        if (Conversations.Count == 0) return;
        if (AnyConversationInUse)
        {
            Error = "Une conversation est en cours d'utilisation : attends la fin de la réponse, de l'enregistrement ou de la lecture.";
            return;
        }
        var answer = System.Windows.MessageBox.Show(
            $"Supprimer les {Conversations.Count} conversations ? Leurs échanges et leurs enregistrements audio seront effacés du disque. Les souvenirs à long terme (Mem0) sont conservés.",
            "Supprimer toutes les conversations", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
            System.Windows.MessageBoxResult.No);
        if (answer != System.Windows.MessageBoxResult.Yes) return;
        var (_, ok) = await DeleteAllConversationsNowAsync();
        if (!ok) Error = "Les conversations ont été retirées de la liste, mais certains fichiers n'ont pas pu être effacés.";
    }

    /// <summary>Removes every conversation and its audio, without asking (the window asks first; an agent confirms).
    /// Gives how many were removed, and false when some files could not be erased.</summary>
    internal async Task<(int Count, bool Ok)> DeleteAllConversationsNowAsync()
    {
        _replay.Stop();
        _previousSpeakerId = null;
        var deleting = _library.DeleteAllAsync();
        ShowCurrentConversation();
        var result = await deleting;
        AppLog.Write($"conversations deleted: all ({result.Count}{(result.Ok ? "" : ", some files left")})");
        Report("conversations_deleted", new { count = result.Count });
        return result;
    }

    public bool HasConversations => Conversations.Count > 0;

    /// <summary>Rebuilds the left pane from the library.</summary>
    private void RefreshConversations()
    {
        Conversations.Clear();
        foreach (var c in _library.Items)
            Conversations.Add(new ConversationItemViewModel(c, c.Id == _library.Current.Id, this));
        OnPropertyChanged(nameof(HasConversations));
        OnPropertyChanged(nameof(CurrentConversationTitle));
        OnPropertyChanged(nameof(CurrentConversationId));
    }

    /// <summary>Shows the current conversation's entries, newest first.</summary>
    private void ShowCurrentConversation()
    {
        var c = _library.Current;
        Exchanges.Clear();
        foreach (var e in c.Entries.Reverse())
        {
            var stats = new MessageStatsViewModel(VoiceName) { Stats = e.Stats };
            Exchanges.Add(ExchangeViewModel.FromSaved(c.Id, e, stats, ToggleReplay));
        }
        OnPropertyChanged(nameof(ExchangeCount));
        OnPropertyChanged(nameof(HasReplayableAudio));
        RefreshConversations();
    }

    // ---- Replay ---------------------------------------------------------------------------

    private ReplayItem ItemFor(ExchangeViewModel e) => new(e.Number,
        e.QuestionAudio is { } q && e.ConversationId is { } id ? _library.AudioPath(id, q) : null,
        e.AnswerAudio is { } a && e.ConversationId is { } id2 ? _library.AudioPath(id2, a) : null);

    /// <summary>An entry's play button: plays it (ending another replay), or stops it while it plays.</summary>
    private void ToggleReplay(ExchangeViewModel entry)
    {
        if (entry.IsPlaying)
        {
            _replay.Stop();
            return;
        }
        if (!CanReplay || !entry.HasAudio) return;
        Error = null;
        _replay.Play([ItemFor(entry)]);
    }

    /// <summary>"Tout lire": every entry with audio, oldest first; pressed again, stops.</summary>
    [RelayCommand]
    private void ReplayAll()
    {
        if (IsReplayingAll)
        {
            _replay.Stop();
            return;
        }
        if (!CanReplay) return;
        var items = Exchanges.Where(e => e.HasAudio).Reverse().Select(ItemFor).ToList();
        if (items.Count == 0) return;
        Error = null;
        _replay.Play(items, all: true);
    }

    /// <summary>The control point's replay of one entry: null, or why it is refused.</summary>
    internal string? PlayEntry(int number)
    {
        var entry = Exchanges.FirstOrDefault(e => e.Number == number);
        if (entry is null) return $"Entry {number} is not in the current conversation.";
        if (!entry.HasAudio) return $"Entry {number} has no saved audio.";
        if (!CanReplay) return "A replay needs no answer being made or read aloud and no recording (as in the window).";
        Error = null;
        _replay.Play([ItemFor(entry)]);
        OnReplayChanged(); // the state an agent reads back is already up to date
        return null;
    }

    /// <summary>The control point's « Tout lire »: null, or why it is refused.</summary>
    internal string? PlayAll()
    {
        if (!CanReplay) return "A replay needs no answer being made or read aloud and no recording (as in the window).";
        var items = Exchanges.Where(e => e.HasAudio).Reverse().Select(ItemFor).ToList();
        if (items.Count == 0) return "No entry of the current conversation has saved audio.";
        Error = null;
        _replay.Play(items, all: true);
        OnReplayChanged();
        return null;
    }

    internal void StopReplay()
    {
        _replay.Stop();
        OnReplayChanged();
    }

    /// <summary>The entry being replayed, or null.</summary>
    internal int? ReplayingEntry => IsReplaying ? _replay.PlayingNumber : null;

    private bool _replayReported;

    private void OnReplayChanged()
    {
        IsReplaying = _replay.IsReplaying;
        if (IsReplaying != _replayReported)
        {
            _replayReported = IsReplaying;
            if (IsReplaying) Report("replay_started", new { all = _replay.IsReplayingAll, entry = _replay.PlayingNumber });
            else Report("replay_stopped");
        }
        IsReplayingAll = IsReplaying && _replay.IsReplayingAll;
        var playing = IsReplaying ? _replay.PlayingNumber : null;
        foreach (var e in Exchanges)
        {
            var now = e.Number == playing;
            if (now && !e.IsPlaying) PlayingEntryChanged?.Invoke(e);
            e.IsPlaying = now;
        }
    }

    // ---- Answer audio -----------------------------------------------------------------------

    /// <summary>The voice has stopped (ended, stopped or replaced): each answer still waiting for its
    /// voice gets what was synthesised, and its final stats.</summary>
    private void FinishAnswerAudio()
    {
        if (_speech.IsSpeaking) return;
        foreach (var (messageId, (conversationId, number)) in _pendingAnswerAudio.ToList())
        {
            _pendingAnswerAudio.Remove(messageId);
            var wav = _recorder.Finish(messageId);
            var stats = _statsById.GetValueOrDefault(messageId)?.Stats;
            var name = $"a{number}.wav";
            _library.UpdateEntry(conversationId, number, e => e with
            {
                AnswerAudio = wav is null ? e.AnswerAudio : name,
                Stats = stats ?? e.Stats,
            }, wav is null ? null : (name, wav));
            if (wav is not null && Exchanges.FirstOrDefault(x => x.ConversationId == conversationId && x.Number == number) is { } shown)
            {
                shown.AnswerAudio = name;
                OnPropertyChanged(nameof(HasReplayableAudio));
            }
        }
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
        if (!value) Asleep = false; // sleep is a state of hands-free listening
    }

    // ---- Startup ------------------------------------------------------------------------

    public async Task InitializeAsync()
    {
        OnPropertyChanged(nameof(HasSettingsErrors));
        await LoadVoicesAsync();
        // « Mains libres » is remembered: listening resumes with it, instead of the app opening checked but deaf
        // until « Écouter » is pressed (2026-11-29). A missing microphone shows its error and leaves it off.
        if (HandsFree && !Listening && !IsEnrolling) Listening = true;
        _ = WarmUpModelsAsync();
    }

    /// <summary>Loads every model in the background at startup (relay model, Gemma, web
    /// search, the allowed voices), so the first question doesn't pay the loading. The result is kept as
    /// the last check run, which « Vérifications » shows until the user runs it again.</summary>
    private async Task WarmUpModelsAsync()
    {
        IReadOnlyList<string> voices = _voiceList?.AllowedIds is { } ids
            ? [.. _voiceList.Voices.Select(v => v.Id).Where(ids.Contains)]
            : [SynthesisVoice()];
        var t0 = Stopwatch.GetTimestamp();
        var run = await Task.Run(() => _diagnostics.RunAsync(voices));
        foreach (var s in run.Steps)
            AppLog.Write($"warm-up: {s.Name} {(s.Ok ? "ok" : s.Skipped ? $"n/a ({s.SkippedBecause})" : $"failed ({s.Error})")} in {s.ElapsedMs:0} ms");
        AppLog.Write($"warm-up: done in {Stopwatch.GetElapsedTime(t0).TotalSeconds:0.0} s · {run.Summary}");
        Post(() => ShowRun(run));
        // The model and the profile file are loaded now: show the voices.
        _speakersLoaded = true;
        Post(RefreshSpeakerProfiles);
        var voiceReady = run.Steps.Any(s => s.Id.StartsWith(CheckIds.Voice, StringComparison.Ordinal) && s.Ok);
        Post(() =>
        {
            GreetAtStartup(voiceReady);
            _nudgesReady = true; // relances may be said from now on
            StartNudgeTimer();
        });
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
        OnPropertyChanged(nameof(ActiveProfileName));
        OnPropertyChanged(nameof(ActiveProfileLabel));
        OnPropertyChanged(nameof(SettingsOwnerLabel));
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
    private string? EnrollNameProblem() => EnrollNameProblem(EnrollName);

    private string? EnrollNameProblem(string name)
    {
        try
        {
            var clean = SpeakerProfileStore.CleanName(name);
            return _speakers.Store!.Profiles.Any(p => SpeakerProfileStore.NameKey(p.Name) == SpeakerProfileStore.NameKey(clean))
                ? $"Le prénom « {clean} » est déjà utilisé."
                : null;
        }
        catch (SpeakerProfileException e)
        {
            return e.Message;
        }
    }

    /// <summary>A sentence read for the enrolment ends by itself once there was enough speech followed by a short silence, instead of
    /// waiting for « Arrêter » (which still works).</summary>
    private void StartEnrollWatch()
    {
        _enrollWatch ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _enrollWatch.Tick -= OnEnrollWatch;
        _enrollWatch.Tick += OnEnrollWatch;
        _enrollWatch.Start();
    }

    private void OnEnrollWatch(object? sender, EventArgs e)
    {
        if (!IsEnrolling || !IsRecording)
        {
            _enrollWatch?.Stop();
            return;
        }
        List<float[]> frames;
        lock (_framesLock) frames = [.. _frames];
        if (!SentenceEnd.Finished(frames, _mic.SampleRate, Settings.VadMinVoiceDb)) return;
        AppLog.Write($"enrolment: sentence {EnrollStep + 1} finished by itself");
        StopRecording();
    }

    /// <summary>After a sentence (kept, or too short), the recording starts again by itself for the next one (or the same one).</summary>
    private async Task ContinueEnrollmentAsync()
    {
        await Task.Delay(700);
        if (IsEnrolling && !IsRecording && !EnrollBusy && _enrollWavs.Count < SpeakerIdentifier.EnrollmentRecordings) StartRecording();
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
                EnrollMessage = $"Enregistrement trop court ({speechMs / 1000:0.0} s de voix, 2 s au minimum) : relis cette phrase.";
                _ = ContinueEnrollmentAsync();
                return;
            }
            _enrollWavs.Add(wav);
            EnrollMessage = "";
            EnrollStep = _enrollWavs.Count;
            if (_enrollWavs.Count < SpeakerIdentifier.EnrollmentRecordings)
            {
                _ = ContinueEnrollmentAsync();
                return;
            }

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
            AddEnrolledVoice(result.Profile!, "window");
            EndEnrollment();
            _ = StartOnboardingForNewProfileAsync(result.Profile!.Id);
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

    internal void RenameSpeaker(SpeakerProfileViewModel profile, string name) => Error = RenameSpeakerById(profile.Id, name);

    /// <summary>The recognised voices (id, first name); empty while recognition is unavailable or not loaded yet.</summary>
    internal IReadOnlyList<(string Id, string Name)> SpeakerList =>
        [.. (_speakers.Store?.Profiles ?? []).Select(p => (p.Id, p.Name))];

    internal bool SpeakersAvailable => _speakers.Store is not null;

    /// <summary>Renames a voice: null, or the reason it is refused (the same as in the window).</summary>
    internal string? RenameSpeakerById(string id, string name)
    {
        string? problem = null;
        try
        {
            _speakers.Store!.Rename(id, name);
            Report("speakers_changed");
        }
        catch (SpeakerProfileException e)
        {
            problem = e.Message;
        }
        RefreshSpeakerProfiles();
        return problem;
    }

    /// <summary>Deletes a voice without asking (the window asks first; an agent confirms): null, or why it failed.</summary>
    internal string? DeleteSpeakerById(string id)
    {
        string? problem = null;
        try
        {
            _speakers.Store!.Delete(id);
            if (_previousSpeakerId == id) _previousSpeakerId = null;
            ForgetProfileSettings(id);
            Report("speakers_changed");
        }
        catch (SpeakerProfileException e)
        {
            problem = e.Message;
        }
        RefreshSpeakerProfiles();
        return problem;
    }

    /// <summary>The control point's enroll_speaker: a voice from a first name and three recordings, each checked for
    /// enough speech as in the window. Returns the new voice's id, or why nothing was added.</summary>
    internal async Task<(string? Id, string? Problem)> EnrollFromRecordingsAsync(string name, IReadOnlyList<(float[] Mono, int Rate)> recordings)
    {
        if (IsEnrolling) return (null, "The window's voice enrolment is open: finish or cancel it first.");
        if (!_speakers.Available) return (null, _speakers.UnavailableReason ?? "La reconnaissance des voix n'est pas disponible.");
        if (EnrollNameProblem(name) is { } nameProblem) return (null, nameProblem);
        var wavs = await Task.Run(() => recordings
            .Select(r => WavEncoder.Encode16BitMono(Resampler.To16kMono([r.Mono], r.Rate), Resampler.ModelSampleRate)).ToList());
        for (var i = 0; i < wavs.Count; i++)
        {
            var speechMs = SpeakerAudio.Prepare(wavs[i]).SpeechMs;
            if (speechMs < SpeakerIdentifier.EnrollmentMinSpeechMs)
                return (null, $"Recording {i + 1} has {speechMs / 1000:0.0} s of speech; at least {SpeakerIdentifier.EnrollmentMinSpeechMs / 1000:0.#} s are needed.");
        }
        try
        {
            var clean = SpeakerProfileStore.CleanName(name);
            var result = await Task.Run(() => _speakers.Enroll(clean, wavs));
            if (result.TooShort.Count > 0 || result.Profile is null)
                return (null, $"Recording(s) {string.Join(", ", result.TooShort.Select(i => i + 1))} too short.");
            AddEnrolledVoice(result.Profile, "control");
            return (result.Profile.Id, null);
        }
        catch (SpeakerProfileException e)
        {
            return (null, e.Message);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            AppLog.Write($"voice enrolment failed: {e.Message}");
            return (null, $"Impossible d'enregistrer la voix : {e.Message}");
        }
    }

    internal void DeleteSpeaker(SpeakerProfileViewModel profile)
    {
        var answer = System.Windows.MessageBox.Show(
            $"Supprimer la voix de « {profile.Name} » ? Son empreinte vocale sera effacée.",
            "Voix reconnues", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        if (answer != System.Windows.MessageBoxResult.Yes) return;
        Error = DeleteSpeakerById(profile.Id);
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
        // The voice is known now (a saved voice that did not change raised no change event): load it and make the
        // acknowledgement clips, so the first question already gets its reaction.
        WarmUp();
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
        // The acknowledgement clips are made first when they are on: the first one loads the voice, as the « Bonjour. »
        // warm-up did.
        if (AcknowledgeEnabled) _ = PrepareAcknowledgementsAsync(SynthesisVoice());
        else _ = _speech.WarmUpAsync(SynthesisVoice());
    }

    private async Task PrepareAcknowledgementsAsync(string? voice)
    {
        await _ack.PrepareAsync(voice).ConfigureAwait(false);
        AppLog.Write($"acknowledgements: {(_ack.IsReady(voice) ? "ready" : "not available")} for voice \"{voice}\"");
    }

    // ---- Commands -----------------------------------------------------------------------


    [RelayCommand]
    private void ToggleLive() => LiveEnabled = !LiveEnabled;

    /// <summary>The notification-area menu's « Mains libres »: stops listening when it is on; otherwise turns hands-free on
    /// and starts listening at once (the window needs « Écouter » for that step, which a hidden app cannot offer).</summary>
    [RelayCommand]
    private void ToggleListening()
    {
        if (Listening)
        {
            Listening = false;
            return;
        }
        HandsFree = true;
        Listening = true;
    }

    /// <summary>What the notification-area icon says the assistant is doing, in a few words.</summary>
    public string TrayState =>
        Asleep ? "en veille"
        : VadState == VadState.Speech ? "je t'écoute…"
        : IsProcessing ? "réponse en cours…"
        : Listening ? "à l'écoute"
        : IsRecording ? "enregistrement…"
        : "prêt";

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
        if (CanEndTurnNow && _vad is { } vad) vad.RequestEnd(); // sent like a pause: listening goes on
        else if (HandsFree) Listening = !Listening;
        else if (IsRecording) StopRecording();
        else StartRecording();
    }

    /// <summary>Arrêter / Escape: the voice goes quiet, the answer being generated is dropped,
    /// a recording in progress is discarded (not sent) and hands-free listening stops.</summary>
    [RelayCommand]
    private void StopAll()
    {
        _replay.Stop();
        StopVoice();
        if (IsRecording)
        {
            _cancelRecording = true;
            StopRecording();
        }
        CancelAnswer();
        Listening = false;
    }

    /// <summary>Drops the answer being generated.</summary>
    private void CancelAnswer()
    {
        if (_answerCts is null) return;
        _answerCts.Cancel();
        _answerCts = null;
        _currentMessageId = null;
        IsProcessing = false;
        SetStreamingText("");
        StreamingQuestion = "";
    }

    private void StopVoice()
    {
        _speech.StopVoice(_currentMessageId);
        ClearPause();
    }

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

    // The question a recording started by an agent belongs to, until it is sent or discarded.
    private ControlQuestion? _recordControl;

    /// <summary>The control point's record start: null, or why it is refused.</summary>
    internal string? StartRecordingFromControl()
    {
        if (HandsFree) return "Hands-free is on: turn hands_free off to record, or use listening.";
        if (IsRecording) return "A recording is already in progress.";
        if (IsEnrolling) return "The window's voice enrolment is open: finish or cancel it first.";
        StartRecording();
        return IsRecording ? null : Error ?? "The microphone could not start.";
    }

    /// <summary>The control point's record stop (send) or cancel (discard): null, or why it is refused.</summary>
    internal string? StopRecordingFromControl(bool send, ControlQuestion control)
    {
        if (CanEndTurnNow && _vad is { } vad)
        {
            // Hands-free: « Envoyer », the speech in progress is sent now; listening goes on.
            if (!send) return "Hands-free speech cannot be cancelled: turn listening off to drop it.";
            Interlocked.Exchange(ref _endTurnControl, control)?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "replaced" });
            vad.RequestEnd();
            return null;
        }
        if (HandsFree) return "Hands-free is on and no speech is in progress: stop sends only while speech is detected.";
        if (!IsRecording) return "Nothing is being recorded with push-to-record.";
        if (IsEnrolling) return "The window's voice enrolment is recording: use its buttons.";
        if (send) Interlocked.Exchange(ref _recordControl, control)?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "replaced" });
        else _cancelRecording = true;
        StopRecording();
        if (!send) control.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "stopped" });
        return null;
    }

    private void StartRecording()
    {
        Error = null;
        LiveText = "";
        _replay.Stop(); // a new recording ends a replay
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
        if (IsEnrolling) StartEnrollWatch();
        // Live preview in transcribe mode only: answering a half-finished question makes no sense.
        if (LiveEnabled && Mode == PipelineMode.Transcribe && !IsEnrolling) _liveTimer.Start();
    }

    private void StopRecording()
    {
        _stopTimestamp = _time.GetTimestamp();
        _durationTimer.Stop();
        _enrollWatch?.Stop();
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
        var control = Interlocked.Exchange(ref _recordControl, null);
        if (_cancelRecording)
        {
            _cancelRecording = false; // the stop button discards the recording
            control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "stopped" });
            return;
        }
        if (frames.Count == 0)
        {
            control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "empty" });
            return;
        }
        if (IsTrainingCommands)
        {
            _ = HandleTrainingRecordingAsync(frames, _mic.SampleRate);
            return;
        }
        if (IsEnrolling)
        {
            _ = HandleEnrollmentRecordingAsync(frames, _mic.SampleRate);
            return;
        }
        _ = HandlePushRecordingAsync(frames, _mic.SampleRate, _stopTimestamp, control);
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
            var request = await Task.Run(() => Convert(frames, _mic.SampleRate, PipelineMode.Transcribe), cts.Token) with { Whisper = UseWhisper };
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
        if (_injecting) return; // audio sent by an agent stands in for the microphone meanwhile
        HandleMicFrame(frame);
    }

    // ---- Audio sent through the local control point ---------------------------------------

    private volatile bool _injecting;
    // The question an agent's microphone audio belongs to, until speech ends (or the audio ends).
    private ControlQuestion? _injectedQuestion;
    // The question of an agent's record stop in hands-free (« Envoyer »), until that speech ends.
    private ControlQuestion? _endTurnControl;
    private readonly SemaphoreSlim _injectLock = new(1, 1);

    /// <summary>Plays an agent's audio into the voice detection in real time, in place of the
    /// microphone (hands-free listening must be on). Its question is the speech that ends meanwhile.</summary>
    internal async Task InjectMicrophoneAsync(float[] mono, int sampleRate, ControlQuestion control)
    {
        var frames = WavDecoder.ToFrames(mono, sampleRate, _mic.SampleRate, MicrophoneCapture.FrameSize, InjectionTailS);
        AppLog.Write($"control: microphone audio, {mono.Length * 1000.0 / sampleRate:0} ms at {sampleRate} Hz");
        // One at a time: a command's result comes back at the end of its speech, while its silent tail still plays; a
        // second clip played meanwhile would feed the detector twice as fast (and end the first one's mic block early).
        await _injectLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Interlocked.Exchange(ref _injectedQuestion, control) is { } earlier)
                earlier.Done.TrySetResult(new QuestionResult { Id = earlier.Id, Status = "replaced" });
            _injecting = true;
            await AudioInjector.PlayAsync(frames, _mic.SampleRate, HandleMicFrame).ConfigureAwait(false);
        }
        finally
        {
            _injecting = false;
            _injectLock.Release();
        }
        // No speech ended while it played: a burst too short, or nothing loud enough.
        if (Interlocked.CompareExchange(ref _injectedQuestion, null, control) == control)
            control.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "dropped" });
    }

    /// <summary>Silence played after an agent's microphone audio, longer than the 900 ms pause.</summary>
    private const double InjectionTailS = 1.5;

    /// <summary>Processes an agent's audio as a push-to-record recording in the current mode.</summary>
    internal Task ProcessRecordingAsync(float[] mono, int sampleRate, ControlQuestion control) =>
        ProcessAudioAsync([mono], sampleRate, _time.GetTimestamp(), control);

    private void HandleMicFrame(float[] frame)
    {
        if (IsRecordingUnsafe) lock (_framesLock) _frames.Add(frame);
        var vad = _vad;
        if (vad is null) return;
        var speaking = _speakingForVad;
        double? echoThreshold = null;
        if (speaking)
        {
            // Learn how loud the assistant's voice comes back, and start speech only above that echo.
            var outputDb = _playback.RecentOutputDb(EchoEstimator.OutputWindowMs);
            _echo.Observe(VoiceActivityDetector.LevelDb(frame), outputDb, frame.Length * 1000.0 / _mic.SampleRate, vad.InSpeech);
            echoThreshold = _echo.ThresholdDb(outputDb, Settings.EchoMarginDb);
        }
        var result = vad.Process(frame, _mic.SampleRate, speaking, echoThreshold);
        LogSpeechLevel(frame, vad);
        // Barge-in: while the assistant speaks, its voice pauses only once the speech is real
        // (long enough not to be dropped), so a knock or a breath doesn't cut the answer. What was
        // said decides at the end: a command acts on the paused answer, a question drops it.
        if (_bargeInPending && vad.SpeechConfirmed)
        {
            _bargeInPending = false;
            AppLog.Write("vad: speech confirmed, pausing the assistant");
            Report("speech_confirmed");
            Post(() =>
            {
                if (_vad != vad) return;
                PauseForBargeIn();
            });
        }
        switch (result.Event)
        {
            case VadEvent.SpeechStarted:
                AppLog.Write($"vad: speech started (floor={vad.FloorDb:0.0} dB, level={VoiceActivityDetector.LevelDb(frame):0.0} dB)");
                var interruptNow = !_speakingForVad;
                _bargeInPending = !interruptNow;
                _speechOverAssistant = !interruptNow;
                _speechStartTs = _time.GetTimestamp();
                Report("speech_started", new { assistant_speaking = _speakingForVad });
                Post(() =>
                {
                    if (_vad != vad) return;
                    if (interruptNow && !AnswerPaused) StopVoice(); // a paused answer waits for what is said
                    // The assistant is speaking: the voice dips at once (a fast fade, the answer keeps its place),
                    // and goes quiet for good only once the burst is confirmed as speech.
                    else if (!interruptNow) _playback.Ducked = true;
                    VadState = VadState.Speech;
                });
                break;
            case VadEvent.PauseStarted:
                StartEarlyTranscript(vad, result);
                break;
            case VadEvent.SpeechEnded:
                AppLog.Write($"vad: speech ended, {Describe(result.Frames!, _mic.SampleRate)}, pause={result.SilenceMs:0} ms");
                // Latency counts from the real end of speech, including the pause wait.
                var stop = _time.GetTimestamp() - (long)(result.SilenceMs / 1000 * _time.TimestampFrequency);
                var frames = result.Frames!.ToList();
                var rate = _mic.SampleRate;
                var interrupt = _bargeInPending; // a question long enough to be sent is real speech
                var overAssistant = _speechOverAssistant;
                var speechStartTs = _speechStartTs;
                // The transcript begun at the pause that ended the recording is the question's: no new transcription.
                var earlyTranscript = result.PauseSerial > 0
                    ? _early.Take(result.PauseSerial, () => StartTranscript(frames, rate))
                    : null;
                if (earlyTranscript is null) _early.Cancel();
                _bargeInPending = false;
                var silenceMs = result.SilenceMs;
                // « Envoyer » from an agent owns the speech it cut; injected audio then owns the next one.
                var control = Interlocked.Exchange(ref _endTurnControl, null)
                    ?? (_injecting ? Interlocked.Exchange(ref _injectedQuestion, null) : null);
                Report("speech_ended", new { ms = Math.Round(frames.Sum(f => f.Length) * 1000.0 / rate), pause_ms = Math.Round(result.SilenceMs) });
                Post(() =>
                {
                    if (_vad != vad)
                    {
                        control?.Done.TrySetResult(new QuestionResult { Id = control.Id, Status = "stopped" });
                        return;
                    }
                    VadState = VadState.Listening;
                    _ = HandleHandsFreeRecordingAsync(frames, rate, stop, control, silenceMs, interrupt, overAssistant, speechStartTs, earlyTranscript);
                });
                break;
            case VadEvent.SpeechDropped:
                _early.Cancel();
                if (Interlocked.Exchange(ref _endTurnControl, null) is { } ended)
                    ended.Done.TrySetResult(new QuestionResult { Id = ended.Id, Status = "dropped" });
                _bargeInPending = false; // the answer keeps playing
                AppLog.Write(result.TooQuiet
                    ? $"vad: too quiet, dropped ({result.VoiceMs:0} ms at {vad.MinVoiceDb:0} dB or more, {VoiceActivityDetector.MinVoiceMs:0} needed; " +
                      $"{Describe(result.Frames!, _mic.SampleRate)}; saved as last-dropped.wav)"
                    : "vad: burst too short, dropped");
                if (result.TooQuiet && result.Frames is { } dropped)
                {
                    var droppedRate = _mic.SampleRate;
                    _ = Task.Run(() => AppLog.SaveRecording(
                        WavEncoder.Encode16BitMono(Resampler.To16kMono([.. dropped], droppedRate), Resampler.ModelSampleRate), dropped: true));
                }
                Report("speech_dropped", new { reason = result.TooQuiet ? "too_quiet" : "too_short" });
                // A short word said firmly can still miss the voiced time a question needs (« Pause. »: 235 ms of the 250): it is
                // checked as a command too, which acts only when the whole recording is exactly one confident command.
                var shortBurst = result.TooQuiet && result.VoiceMs < MinCommandVoiceMs ? null : result.Frames?.ToList();
                var burstRate = _mic.SampleRate;
                var burstSilence = result.SilenceMs;
                Post(() =>
                {
                    if (_vad != vad) return;
                    VadState = VadState.Listening;
                    if (_pausedByBargeIn) ResumeVoice(); // not speech after all: the answer goes on
                    else if (!_playback.Paused) _playback.Ducked = false; // a knock: the voice returns on its own
                    // Too short for a question, but maybe a one-word command (« stop »).
                    if (shortBurst is { Count: > 0 }) _ = HandleShortBurstAsync(shortBurst, burstRate, burstSilence);
                });
                break;
        }
    }

    /// <summary>The voiced time a recording dropped as too quiet needs to be checked as a command (a knock or a breath has less).</summary>
    private const double MinCommandVoiceMs = 120;

    // Diagnostic: one log line per second of hands-free speech (capture thread only).
    private int _levelFrames;

    // Speech started while the assistant was speaking; its voice stops once the speech is
    // confirmed (capture thread only).
    private bool _bargeInPending;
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

    /// <summary>The echo gain learned so far (dB), or null while unknown.</summary>
    public double? EchoGainDb => _echo.GainDb;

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
            _vad = new VoiceActivityDetector(Settings.VadMinVoiceDb);
            ApplyPauses(_vad);
            _echo.Reset(); // the input device may be another one than last time
            _vad.EarlyTranscriptAfterMs = Settings.EarlyTranscriptAfterMs;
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
        _early.Cancel();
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
                Whisper = UseWhisper,
                Transcript = transcript,
                // A recognised person other than the active profile answers with their own settings.
                SettingsFor = who => ProfileSettingsFor(who) is { } s
                    ? s with { Expressive = speak && s.Expressive, BrowsePages = s.BrowsePages && BrowserAvailable }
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
                        AppLog.Write($"done: question=\"{question}\" text=\"{(full.Length > 200 ? full[..200] + "…" : full)}\" first={c.Stats.FirstTokenMs} gen={c.Stats.GenerateMs} tokens={c.Stats.PromptTokens}->{c.Stats.CompletionTokens} from={c.Stats.AnswerFrom}");
                        var total = _time.GetElapsedTime(tStart).TotalMilliseconds;
                        stats.Update(s => s with { Server = c.Stats, ClientFirstTokenMs = clientFirstTokenMs, ClientTotalMs = total });
                        break;
                }
                if (spokenCommand is not null) break;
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
            if (full.Length == 0)
            {
                AppLog.Write("empty transcript: nothing to show");
                Error = $"{(TranscriberId == Transcribers.Whisper ? "Whisper" : "Gemma")} n'a rien renvoyé pour cet enregistrement (aucun texte).";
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
            Error = e.Message;
            SetStreamingText("");
            StreamingQuestion = "";
            StreamingSearches = SearchLines.Empty;
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            Finish("failed", $"LiteLLM unreachable: {e.Message}");
            Report("failed", new { id = msg.Id, control_id = control?.Id, status = "failed", error = e.Message });
            Error = $"LiteLLM unreachable: {e.Message}";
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
            StorePersonal().ApplyTo(new UserPreferences
            {
                VoicesUrl = VoicesUrl == Settings.VoicesEndpoint ? null : VoicesUrl, // only a change is remembered
                MinimizeToTray = MinimizeToTray,
                TrayNoticeShown = _trayNoticeShown,
                VoiceCommands = VoiceCommandsEnabled,
                ShowWebView = ShowWebView,
                Notebooks = Notebooks,
                RecognizeSpeakers = RecognizeSpeakers,
                OfferProfiles = OfferProfiles,
                NewVoiceMode = NewVoiceMode,
                StartupGreeting = StartupGreeting,
                Nudges = NudgesEnabled,
                AutoUpdate = AutoUpdate,
                LastGreeting = _lastGreeting,
                HandsFree = HandsFree,
                LiveEnabled = LiveEnabled,
                ListPaneWidth = Math.Round(ListPaneWidth),
                WebViewHeight = Math.Round(WebViewHeight),
                SideView = SideView,
                SideBarOpen = SideBarOpen,
                HistoryPaneWidth = Math.Round(HistoryPaneWidth),
                HistoryOpen = HistoryOpen,
            }).Save(_preferencesPath);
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
        _replay.Dispose();
        _speech.Stop();
        _store.Dispose();
        _mic.Dispose();
        _playback.Dispose();
        _speakers.Dispose();
        _commandRecognizer.Dispose();
        try { _pageBrowser.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { } // closing Edge must not block the exit
    }
}
