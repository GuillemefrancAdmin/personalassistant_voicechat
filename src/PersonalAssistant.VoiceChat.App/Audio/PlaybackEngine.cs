using System.Diagnostics;
using System.Runtime.InteropServices;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Tts;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace PersonalAssistant.VoiceChat.App.Audio;

/// <summary>One always-open WASAPI output that plays a <see cref="ScheduledMixer"/> at the
/// device's own rate (the speech queue resamples Voice Studio's 24 kHz audio to it), so
/// consecutive chunks join without device start gaps.</summary>
public sealed class PlaybackEngine : IAudioScheduler, IDisposable
{
    private const int LatencyMs = 50;
    private readonly object _lock = new();
    private WasapiPlayer? _output;
    private ScheduledMixer _mixer;

    public PlaybackEngine()
    {
        _mixer = new ScheduledMixer(DeviceSampleRate());
        _mixer.Idle += OnMixerIdle;
    }

    public event Action? Idle;

    /// <summary>Raised when the output device fails (the next chunk reopens it).</summary>
    public event Action<string>? Failed;

    public int SampleRate => _mixer.SampleRate;

    public bool IsPlaying => _mixer.IsPlaying;

    public ScheduleResult Schedule(float[] samples, double pauseAfterS, string? messageId)
    {
        lock (_lock) EnsureOutput();
        return _mixer.Schedule(samples, pauseAfterS, messageId);
    }

    public void Stop() => _mixer.Stop();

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
            _mixer.Stop();
            _mixer = new ScheduledMixer(mix.SampleRate);
            _mixer.Idle += OnMixerIdle;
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
            if (_output is null) return;
            _output.PlaybackStopped -= OnPlaybackStopped;
            _output.Dispose();
            _output = null;
        }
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
