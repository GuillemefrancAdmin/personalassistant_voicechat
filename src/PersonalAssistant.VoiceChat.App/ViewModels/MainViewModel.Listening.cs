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

/// <summary>Listening: the microphone, the voice activity detector and the frames of one turn, pushed by hand (« Push-to-record »), handed in through the local control point, or captured hands-free while the assistant waits for the user to talk.</summary>
public partial class MainViewModel
{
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
            _startCapture(_mic);
            AppLog.Write($"record start: device=\"{_mic.DeviceName}\" rate={_mic.SampleRate} comms={_mic.CommunicationsMode}");
        }
        catch (MicrophoneUnavailableException e)
        {
            AppLog.Write($"record start failed: {e.InnerException?.Message}");
            ShowError(e, retry: () => { if (!IsRecording && !HandsFree) StartRecording(); });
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
        var listening = Listening;
        ShowError(e, retry: () => { if (listening) Listening = true; else if (!IsRecording && !HandsFree) StartRecording(); });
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
            _startCapture(_mic);
            AppLog.Write($"listen start: device=\"{_mic.DeviceName}\" rate={_mic.SampleRate} comms={_mic.CommunicationsMode}");
            VadState = VadState.Listening;
        }
        catch (MicrophoneUnavailableException e)
        {
            _vad = null;
            ShowError(e, retry: () => Listening = true);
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

}
