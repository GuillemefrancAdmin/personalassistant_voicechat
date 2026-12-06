using System.Diagnostics;
using System.Runtime.InteropServices;
using PersonalAssistant.VoiceChat.Core.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace PersonalAssistant.VoiceChat.App.Audio;

/// <summary>WASAPI shared-mode microphone capture, delivered as mono float frames of
/// <see cref="FrameSize"/> samples at the device rate. Plain shared mode by default (the
/// unprocessed microphone signal); see <see cref="UseCommunicationsMode"/>.</summary>
public sealed class MicrophoneCapture : IDisposable
{
    public const int FrameSize = 1024;

    private readonly object _lock = new();
    private readonly float[] _recent = new float[Spectrum.FftSize];
    private int _recentPos;
    private readonly List<float> _pending = new(FrameSize * 2);
    private WasapiRecorder? _recorder;
    private MMDevice? _device;
    private WaveFormat? _format;
    private bool _isFloat;

    public int SampleRate => _format?.SampleRate ?? 48000;

    /// <summary>True when the communications (echo-cancelling) mode was accepted.</summary>
    public bool CommunicationsMode { get; private set; }

    /// <summary>Raised on the capture thread with each mono frame (exactly <see cref="FrameSize"/> samples).</summary>
    public event Action<float[]>? FrameAvailable;

    /// <summary>Raised when the device fails while capturing (unplugged, disabled).</summary>
    public event Action<Exception>? Failed;

    /// <summary>The capture device to open (its endpoint id), or null for the Windows default (« Micro » in Réglages).</summary>
    public string? DeviceId { get; set; }

    /// <summary>The name of the device opened last (for the log), or null before the first start.</summary>
    public string? DeviceName { get; private set; }

    /// <summary>Raised once per chosen device when it is not there (unplugged, disabled) and the default is used instead;
    /// gives the missing id.</summary>
    public event Action<string>? DeviceMissing;

    private string? _missingReported;

    /// <summary>Opens the default capture device and starts capturing.
    /// Throws <see cref="MicrophoneUnavailableException"/> when no microphone can be opened.</summary>
    public void Start()
    {
        if (_recorder is not null) return;
        lock (_lock)
        {
            Array.Clear(_recent);
            _recentPos = 0;
            _pending.Clear();
        }
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            _device = DeviceId is { } id ? Chosen(enumerator, id) : null;
            _device ??= enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
            DeviceName = _device.FriendlyName;
        }
        catch (COMException e)
        {
            throw new MicrophoneUnavailableException(e);
        }
        if (UseCommunicationsMode)
        {
            try
            {
                StartRecorder(communications: true);
                CommunicationsMode = true;
                return;
            }
            catch (Exception first) when (IsDeviceError(first))
            {
                Trace.WriteLine($"[mic] communications mode unavailable: {first.Message}");
                DisposeRecorder();
            }
        }
        try
        {
            StartRecorder(communications: false);
            CommunicationsMode = false;
        }
        catch (Exception e) when (IsDeviceError(e))
        {
            DisposeRecorder();
            _device?.Dispose();
            _device = null;
            throw new MicrophoneUnavailableException(e);
        }
    }

    /// <summary>Open the stream in Windows' communications mode (echo cancellation, noise
    /// suppression). Off by default: on some headsets (e.g. Razer Barracuda X) that processing
    /// gates the voice down to near-silence, and the model then hears nothing.</summary>
    public bool UseCommunicationsMode { get; set; }

    private void StartRecorder(bool communications)
    {
        var builder = new WasapiRecorderBuilder().WithDevice(_device!).WithSharedMode().WithEventSync();
        if (communications) builder = builder.WithCommunicationsMode();
        var recorder = builder.Build();
        _recorder = recorder;
        _format = recorder.WaveFormat;
        _isFloat = _format.Encoding == WaveFormatEncoding.IeeeFloat
            || (_format is WaveFormatExtensible ext && ext.SubFormat == AudioMediaSubtypes.MEDIASUBTYPE_IEEE_FLOAT);
        recorder.DataAvailable += OnData;
        recorder.RecordingStopped += OnStopped;
        recorder.StartRecording();
    }

    public void Stop()
    {
        DisposeRecorder();
        _device?.Dispose();
        _device = null;
    }

    /// <summary>Copies the most recent <see cref="Spectrum.FftSize"/> samples (oldest first).</summary>
    public void CopyRecent(Span<float> destination)
    {
        lock (_lock)
        {
            for (var i = 0; i < _recent.Length && i < destination.Length; i++)
                destination[i] = _recent[(_recentPos + i) % _recent.Length];
        }
    }

    private void OnData(ReadOnlySpan<byte> buffer, AudioClientBufferFlags flags, long devicePosition, long qpcPosition)
    {
        var format = _format!;
        var channels = format.Channels;
        var frames = buffer.Length / format.BlockAlign;
        var mono = new float[frames];
        if ((flags & AudioClientBufferFlags.Silent) == 0) ReadMono(buffer, frames, channels, _isFloat, format.BitsPerSample, mono);
        List<float[]> ready = [];
        lock (_lock)
        {
            _pending.AddRange(mono);
            while (_pending.Count >= FrameSize)
            {
                var frame = _pending.GetRange(0, FrameSize).ToArray();
                _pending.RemoveRange(0, FrameSize);
                foreach (var v in frame)
                {
                    _recent[_recentPos] = v;
                    _recentPos = (_recentPos + 1) % _recent.Length;
                }
                ready.Add(frame);
            }
        }
        foreach (var frame in ready) FrameAvailable?.Invoke(frame);
    }

    private void OnStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception is not null && sender == _recorder) Failed?.Invoke(new MicrophoneUnavailableException(e.Exception));
    }

    private static void ReadMono(ReadOnlySpan<byte> bytes, int frames, int channels, bool isFloat, int bits, float[] mono)
    {
        if (isFloat && bits == 32)
        {
            var src = MemoryMarshal.Cast<byte, float>(bytes);
            for (var i = 0; i < frames; i++)
            {
                float sum = 0;
                for (var c = 0; c < channels; c++) sum += src[i * channels + c];
                mono[i] = sum / channels;
            }
        }
        else if (bits == 16)
        {
            var src = MemoryMarshal.Cast<byte, short>(bytes);
            for (var i = 0; i < frames; i++)
            {
                float sum = 0;
                for (var c = 0; c < channels; c++) sum += src[i * channels + c] / 32768f;
                mono[i] = sum / channels;
            }
        }
        else if (bits == 32)
        {
            var src = MemoryMarshal.Cast<byte, int>(bytes);
            for (var i = 0; i < frames; i++)
            {
                float sum = 0;
                for (var c = 0; c < channels; c++) sum += src[i * channels + c] / 2147483648f;
                mono[i] = sum / channels;
            }
        }
    }

    /// <summary>The chosen device when it is there and active; else null (the default is used) and DeviceMissing once.</summary>
    private MMDevice? Chosen(MMDeviceEnumerator enumerator, string id)
    {
        try
        {
            var device = enumerator.GetDevice(id);
            if (device.State == DeviceState.Active)
            {
                _missingReported = null;
                return device;
            }
            device.Dispose();
        }
        catch (COMException) { } // no such endpoint
        catch (ArgumentException) { }
        if (_missingReported != id)
        {
            _missingReported = id;
            DeviceMissing?.Invoke(id);
        }
        return null;
    }

    private static bool IsDeviceError(Exception e) =>
        e is COMException or InvalidOperationException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private void DisposeRecorder()
    {
        var recorder = _recorder;
        _recorder = null;
        if (recorder is null) return;
        recorder.DataAvailable -= OnData;
        recorder.RecordingStopped -= OnStopped;
        try
        {
            recorder.StopRecording();
        }
        catch (Exception e) when (IsDeviceError(e)) { }
        recorder.Dispose();
    }

    public void Dispose() => Stop();
}
