using PersonalAssistant.VoiceChat.Core.Tts;
using NAudio.Wave;

namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>Always-on mono sample source that plays scheduled chunks on a sample-accurate
/// timeline (the role Web Audio's <c>source.start(when)</c> played in the web UI). The clock
/// is the number of samples rendered so far; silence is rendered between chunks.</summary>
public sealed class ScheduledMixer(int sampleRate) : ISampleProvider, IAudioScheduler
{
    public const double StartDelayS = 0.05; // scheduling headroom before a chunk that starts now

    private readonly object _lock = new();
    private readonly List<(long Start, float[] Data)> _entries = [];
    private long _clock;
    private long _prevEnd; // where scheduled audio (plus its pause) ends
    private string? _prevMessageId;

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);
    public int SampleRate => sampleRate;

    /// <summary>Output latency added to the reported start time (device buffer), in seconds.</summary>
    public double OutputLatencyS { get; set; }

    /// <summary>Samples rendered so far.</summary>
    public long Clock { get { lock (_lock) return _clock; } }

    public bool IsPlaying { get { lock (_lock) return _entries.Count > 0; } }

    public event Action? Idle;

    public ScheduleResult Schedule(float[] samples, double pauseAfterS, string? messageId)
    {
        lock (_lock)
        {
            var now = _clock;
            var earliest = now + (long)Math.Round(StartDelayS * sampleRate);
            var start = Math.Max(earliest, _prevEnd);
            // The player ran dry and waited for this chunk.
            var stallS = _prevMessageId is not null && _prevMessageId == messageId && earliest > _prevEnd
                ? (earliest - _prevEnd) / (double)sampleRate
                : 0;
            if (samples.Length > 0) _entries.Add((start, samples));
            _prevEnd = start + samples.Length + (long)Math.Round(pauseAfterS * sampleRate);
            _prevMessageId = messageId;
            return new ScheduleResult((start - now) / (double)sampleRate + OutputLatencyS, stallS);
        }
    }

    public void Stop()
    {
        bool wasPlaying;
        lock (_lock)
        {
            wasPlaying = _entries.Count > 0;
            _entries.Clear();
            _prevEnd = 0;
            _prevMessageId = null;
        }
        if (wasPlaying) Idle?.Invoke();
    }

    public int Read(Span<float> buffer)
    {
        bool becameIdle;
        lock (_lock)
        {
            buffer.Clear();
            var from = _clock;
            var to = from + buffer.Length;
            var hadEntries = _entries.Count > 0;
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                var (start, data) = _entries[i];
                var end = start + data.Length;
                if (end <= from)
                {
                    _entries.RemoveAt(i);
                    continue;
                }
                if (start >= to) continue;
                var a = Math.Max(start, from);
                var b = Math.Min(end, to);
                var src = data.AsSpan((int)(a - start), (int)(b - a));
                var dst = buffer.Slice((int)(a - from), (int)(b - a));
                for (var k = 0; k < src.Length; k++) dst[k] += src[k];
                if (end <= to) _entries.RemoveAt(i);
            }
            _clock = to;
            becameIdle = hadEntries && _entries.Count == 0;
        }
        if (becameIdle) Idle?.Invoke();
        return buffer.Length;
    }
}
