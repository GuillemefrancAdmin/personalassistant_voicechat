using System.Diagnostics;
using System.Runtime.InteropServices;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Tts;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace PersonalAssistant.VoiceChat.App.Audio;

/// <summary>One always-open WASAPI output that plays a <see cref="ScheduledMixer"/> at the
/// device's own rate (the speech queue resamples Voice Studio's 24 kHz audio to it), so
/// consecutive chunks join without device start gaps. It follows the Windows default output:
/// when that changes, the output is reopened on the new device.</summary>
public sealed class PlaybackEngine : IAudioScheduler, IDisposable
{
    private const int LatencyMs = 50;
    private readonly object _lock = new();
    private WasapiPlayer? _output;
    private ScheduledMixer _mixer;
    private readonly MMDeviceEnumerator _notifier = new();
    private readonly MMDeviceNotificationClient _devices;
    private bool _disposed;

    public PlaybackEngine()
    {
        _mixer = new ScheduledMixer(DeviceSampleRate());
        _mixer.Idle += OnMixerIdle;
        // Raised on a Windows audio thread that must not open or close streams: hand it off.
        _devices = _notifier.CreateNotificationClient(useSynchronizationContext: false);
        _devices.DefaultDeviceChanged += (_, e) =>
        {
            if (e.Flow == DataFlow.Render && e.Role == Role.Console) Task.Run(OnDefaultDeviceChanged);
        };
    }

    public event Action? Idle;

    /// <summary>Raised when the default output device changes: how loud the voice reaches the microphone must be
    /// learned again.</summary>
    public event Action? OutputDeviceChanged;

    /// <summary>Raised when the output device fails (the next chunk reopens it).</summary>
    public event Action<string>? Failed;

    public int SampleRate => _mixer.SampleRate;

    /// <summary>The mouth frames of what is rendered, filled only while the face is on (<see cref="SetFace"/>).</summary>
    public MouthTrack MouthTrack { get; } = new();

    private bool _faceOn;

    /// <summary>Starts or stops analysing the rendered audio for the talking face. Off costs nothing.</summary>
    public void SetFace(bool on)
    {
        lock (_lock)
        {
            _faceOn = on;
            _mixer.Tap = on ? MouthTrack : null;
            if (!on) MouthTrack.Clear();
        }
        Trace.WriteLine($"[face] mouth analysis {(on ? "on" : "off")}");
    }

    /// <summary>The position on the mixer's clock of the sound being heard now: what was rendered minus the
    /// output buffer (<see cref="LatencyMs"/>).</summary>
    public long HeardClock => _mixer.Clock - (long)(LatencyMs / 1000.0 * _mixer.SampleRate);

    public bool IsPlaying => _mixer.IsPlaying;

    /// <summary>The loudest 10 ms block rendered in the last <paramref name="windowMs"/> (dBFS): what the speakers
    /// are playing, to predict the echo at the microphone.</summary>
    public double RecentOutputDb(double windowMs) => _mixer.Levels.RecentMaxDb(windowMs);

    public ScheduleResult Schedule(float[] samples, double pauseAfterS, string? messageId)
    {
        lock (_lock) EnsureOutput();
        return _mixer.Schedule(samples, pauseAfterS, messageId);
    }

    public void Stop() => _mixer.Stop();

    /// <summary>Pauses or resumes what is playing (answer or replay) at the exact sample; see <see cref="ScheduledMixer.Paused"/>.</summary>
    public bool Paused
    {
        get => _mixer.Paused;
        set => _mixer.Paused = value;
    }

    /// <summary>Ducks the voice (a fast fade toward silence while the answer keeps its place) or brings it back;
    /// see <see cref="ScheduledMixer.Ducked"/>.</summary>
    public bool Ducked
    {
        get => _mixer.Ducked;
        set => _mixer.Ducked = value;
    }

    private void OnMixerIdle() => Idle?.Invoke();

    private static int DeviceSampleRate()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
            using var client = device.CreateAudioClient();
            return client.MixFormat.SampleRate;
        }
        catch (COMException)
        {
            return VoiceStudioClient.PcmSampleRate;
        }
    }

    // Called under _lock.
    private void EnsureOutput()
    {
        if (_output is not null) return;
        using var enumerator = new MMDeviceEnumerator();
        var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
        WaveFormat mix;
        using (var client = device.CreateAudioClient()) mix = client.MixFormat;
        if (mix.SampleRate != _mixer.SampleRate)
        {
            // The default device changed rate: start a new timeline at the new rate.
            _mixer.Idle -= OnMixerIdle;
            _mixer.Tap = null;
            _mixer.Stop();
            _mixer = new ScheduledMixer(mix.SampleRate);
            _mixer.Idle += OnMixerIdle;
            MouthTrack.Clear(); // a new timeline: the earlier frames belong to the old clock
            _mixer.Tap = _faceOn ? MouthTrack : null;
        }
        _mixer.OutputLatencyS = LatencyMs / 1000.0;
        ISampleProvider source = _mixer;
        if (mix.Channels > 1) source = new ChannelFanOut(_mixer, mix.Channels);
        var output = new WasapiPlayerBuilder().WithDevice(device).WithSharedMode().WithEventSync().WithLatency(LatencyMs).Build();
        output.PlaybackStopped += OnPlaybackStopped;
        output.Init(new SampleToWaveProvider(source));
        output.Play();
        _output = output;
    }

    /// <summary>The default output changed: close the current output and, if audio is playing,
    /// reopen at once on the new device (same mixer, so the queued chunks keep their timing).
    /// Otherwise the next chunk opens it.</summary>
    private void OnDefaultDeviceChanged()
    {
        OutputDeviceChanged?.Invoke();
        lock (_lock)
        {
            if (_disposed || _output is null) return;
            CloseOutput();
            if (!_mixer.IsPlaying) return;
            try
            {
                EnsureOutput();
            }
            catch (Exception e) when (e is COMException or InvalidOperationException)
            {
                Trace.WriteLine($"[playback] reopen on the new default device failed: {e.Message}");
            }
        }
    }

    // Called under _lock.
    private void CloseOutput()
    {
        if (_output is null) return;
        _output.PlaybackStopped -= OnPlaybackStopped;
        _output.Dispose();
        _output = null;
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        lock (_lock)
        {
            if (sender != _output) return;
            _output?.Dispose();
            _output = null;
        }
        _mixer.Stop();
        if (e.Exception is not null)
        {
            Trace.WriteLine($"[playback] {e.Exception.Message}");
            Failed?.Invoke($"TTS: {e.Exception.Message}");
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            CloseOutput();
        }
        _devices.Dispose();
        _notifier.Dispose();
    }

    /// <summary>Copies a mono source to every output channel.</summary>
    private sealed class ChannelFanOut(ISampleProvider mono, int channels) : ISampleProvider
    {
        private float[] _buffer = [];
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(mono.WaveFormat.SampleRate, channels);

        public int Read(Span<float> buffer)
        {
            var frames = buffer.Length / channels;
            if (_buffer.Length < frames) _buffer = new float[frames];
            var read = mono.Read(_buffer.AsSpan(0, frames));
            for (var i = 0; i < read; i++)
            {
                var v = _buffer[i];
                for (var c = 0; c < channels; c++) buffer[i * channels + c] = v;
            }
            return read * channels;
        }
    }
}
