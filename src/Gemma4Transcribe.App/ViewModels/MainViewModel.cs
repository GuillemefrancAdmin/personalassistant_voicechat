using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gemma4Transcribe.App.Audio;
using Gemma4Transcribe.Core.Audio;
using Gemma4Transcribe.Core.Configuration;
using Gemma4Transcribe.Core.Llm;
using Gemma4Transcribe.Core.Presentation;
using Gemma4Transcribe.Core.Text;
using Gemma4Transcribe.Core.Tts;

namespace Gemma4Transcribe.App.ViewModels;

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

    // Current answer.
    private CancellationTokenSource? _answerCts;
    private string? _currentMessageId;

    // Coalesced streaming text updates (at most one per rendered frame).
    private string _pendingStreamingText = "";
    private bool _streamingUpdateQueued;

    public MainViewModel(AppSettings settings, HttpClient llmHttp, HttpClient voiceHttp, string preferencesPath)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        Settings = settings;
        _preferencesPath = preferencesPath;
        _pipeline = new AnswerPipeline(new LiteLlmClient(llmHttp, settings.LiteLlmBaseUrl, settings.LiteLlmApiKey), settings);
        _voiceStudio = new VoiceStudioClient(voiceHttp, settings);
        _playback = new PlaybackEngine();
        _speech = new SpeechQueue(_voiceStudio, _playback, () => string.IsNullOrEmpty(Voice) ? null : Voice);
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
    public ObservableCollection<ExchangeViewModel> Exchanges { get; } = [];
    public ObservableCollection<VoiceOption> Voices { get; } = [];
    public IReadOnlyList<ChunkingOption> ChunkingOptions { get; } = [.. TtsChunking.All.Select(c => new ChunkingOption(c.Id, c.Label, c.Help))];

    // ---- Observable state ---------------------------------------------------------------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsAnswerMode), nameof(IsTranscribeMode), nameof(StatusText), nameof(ShowSpeakOptions))]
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

    [ObservableProperty]
    public partial bool Relay { get; set; }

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
    }

    [RelayCommand]
    private async Task LoadVoicesAsync()
    {
        VoicesError = null;
        try
        {
            var list = await _voiceStudio.ListVoicesAsync(CancellationToken.None);
            if (string.IsNullOrEmpty(Voice)) Voice = list.Default.Length > 0 ? list.Default : "default";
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
    }

    private string? VoiceName(string? id) => Voices.FirstOrDefault(v => v.Id == id && v.Group.Length > 0)?.Display is { } d
        ? d.Split(" (")[0]
        : id;

    /// <summary>Loads the TTS model and voice before the first answer.</summary>
    private void WarmUp()
    {
        if (!_initialized || Mode != PipelineMode.Answer || !SpeakAnswers || string.IsNullOrEmpty(Voice)) return;
        _ = _speech.WarmUpAsync(Voice);
    }

    // ---- Commands -----------------------------------------------------------------------

    [RelayCommand]
    private void ToggleSettings() => ShowSettings = !ShowSettings;

    [RelayCommand]
    private void ToggleLive() => LiveEnabled = !LiveEnabled;

    [RelayCommand]
    private void RecordButton()
    {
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
        if (LiveEnabled && Mode == PipelineMode.Transcribe) _liveTimer.Start();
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
        if (vad.InSpeech) LogSpeechLevel(frame, vad);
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
        AppLog.Write($"vad: in speech, last 1 s min={_levelMin:0.0} max={_levelMax:0.0} dB, pause={vad.SilenceMs:0} ms, floor={vad.FloorDb:0.0}");
        _levelFrames = 0;
        _levelMin = 0;
        _levelMax = -200;
    }

    // Read from the capture thread; set on the UI thread before the mic starts/stops.
    private volatile bool _isRecordingUnsafe;
    private bool IsRecordingUnsafe => _isRecordingUnsafe;
    partial void OnIsRecordingChanged(bool value) => _isRecordingUnsafe = value;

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
        var mode = Mode;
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
        try
        {
            var request = await Task.Run(
                () => Convert(frames, sampleRate, mode, speak && Expressive, mode == PipelineMode.Answer && Relay), cts.Token);
            AppLog.SaveRecording(request.Wav);
            AppLog.Write($"send {mode}: audio={request.AudioMs} ms, convert={request.ConvertMs} ms, wav={request.Wav.Length} bytes, expressive={request.Expressive}, relay={request.Relay}");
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
                    case TextDelta d:
                        clientFirstTokenMs ??= _time.GetElapsedTime(tStart).TotalMilliseconds;
                        full += d.Text;
                        SetStreamingText(mode == PipelineMode.Answer ? SoundTags.StripForDisplay(full) : full);
                        if (speak) foreach (var chunk in chunker.Feed(full, false)) _speech.Enqueue(chunk, msg);
                        break;
                    case Completed c:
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
                var number = Exchanges.Count + 1;
                Exchanges.Insert(0, mode == PipelineMode.Answer
                    ? new ExchangeViewModel(number, null, question, SoundTags.StripForDisplay(full), stats)
                    : new ExchangeViewModel(number, full, null, null, stats));
            }
            SetStreamingText("");
            StreamingQuestion = "";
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
        }
        catch (Exception e) when (e is HttpRequestException or IOException)
        {
            Error = $"LiteLLM unreachable: {e.Message}";
            SetStreamingText("");
            StreamingQuestion = "";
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
    }
}
