using PersonalAssistant.VoiceChat.Core.Tts;
using NAudio.Wave;

namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>Sees every block the mixer renders, to animate the talking face. Called on the audio thread:
/// it must be quick and must not call back into the mixer.</summary>
public interface IMixerTap
{
    /// <param name="startClock">The mixer's clock at the first sample of the block.</param>
    /// <param name="messageId">Message id of the scheduled entry that covers most of the block.</param>
    /// <param name="hasEntry">Some scheduled audio is part of the block (false: only silence).</param>
    void OnBlock(long startClock, ReadOnlySpan<float> samples, int sampleRate, string? messageId, bool hasEntry);
}

/// <summary>Always-on mono sample source that plays scheduled chunks on a sample-accurate
/// timeline (the role Web Audio's <c>source.start(when)</c> played in the web UI). The clock
/// is the number of samples rendered so far; silence is rendered between chunks.</summary>
public sealed class ScheduledMixer(int sampleRate) : ISampleProvider, IAudioScheduler
{
    public const double StartDelayS = 0.05; // scheduling headroom before a chunk that starts now
    public const double DuckDownS = 0.08; // the voice fades to silence this fast when ducked...
    public const double DuckUpS = 0.25; // ...and returns this fast when un-ducked

    private readonly object _lock = new();
    private readonly List<(long Start, float[] Data, string? Id)> _entries = [];
    private long _clock;
    private long _prevEnd; // where scheduled audio (plus its pause) ends
    private string? _prevMessageId;
    private bool _paused;
    private bool _ducked;
    private double _duckGain = 1; // current gain of the ramp, 0..1

    public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1);
    public int SampleRate => sampleRate;

    /// <summary>Output latency added to the reported start time (device buffer), in seconds.</summary>
    public double OutputLatencyS { get; set; }

    /// <summary>Samples rendered so far.</summary>
    public long Clock { get { lock (_lock) return _clock; } }

    public bool IsPlaying { get { lock (_lock) return _entries.Count > 0; } }

    /// <summary>Paused: silence is rendered and the clock stands still, so every scheduled chunk keeps its place and
    /// playing resumes from the exact sample (mid-word). Chunks can still be scheduled. <see cref="Stop"/> unpauses.</summary>
    public bool Paused
    {
        get { lock (_lock) return _paused; }
        set { lock (_lock) _paused = value; }
    }

    /// <summary>Ducked: the voice ramps down to silence (<see cref="DuckDownS"/>) while the clock keeps running, so the
    /// answer goes on underneath and comes back (<see cref="DuckUpS"/>) at the place it has reached. Unlike
    /// <see cref="Paused"/>, nothing waits: used while a burst of speech is not yet known to be real. A paused mixer
    /// renders silence whatever the duck; <see cref="Stop"/> clears the duck.</summary>
    public bool Ducked
    {
        get { lock (_lock) return _ducked; }
        set { lock (_lock) _ducked = value; }
    }

    /// <summary>The gain the voice is rendered at now (1 = full, 0 = silent).</summary>
    public double DuckGain { get { lock (_lock) return _duckGain; } }

    /// <summary>Optional listener of every rendered block (the talking face); null costs nothing.</summary>
    public IMixerTap? Tap { get; set; }

    /// <summary>How loud the rendered output has been over the last second (10 ms blocks, after ducking): the echo
    /// the microphone may pick up is predicted from it.</summary>
    public OutputLevels Levels { get; } = new(sampleRate);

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
            if (samples.Length > 0) _entries.Add((start, samples, messageId));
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
            _paused = false;
            _ducked = false;
            _duckGain = 1;
        }
        if (wasPlaying) Idle?.Invoke();
    }

    /// <summary>Multiplies the block by the duck ramp, one step per sample (called under the lock).</summary>
    private void ApplyDuck(Span<float> buffer)
    {
        var down = 1.0 / (DuckDownS * sampleRate);
        var up = 1.0 / (DuckUpS * sampleRate);
        var gain = _duckGain;
        for (var i = 0; i < buffer.Length; i++)
        {
            gain = _ducked ? Math.Max(0, gain - down) : Math.Min(1, gain + up);
            buffer[i] *= (float)gain;
        }
        _duckGain = gain;
    }

    public int Read(Span<float> buffer)
    {
        bool becameIdle;
        long from;
        string? heardId = null;
        long bestOverlap = 0;
        lock (_lock)
        {
            buffer.Clear();
            if (_paused)
            {
                Levels.Add(buffer); // silence: the echo history fades while paused
                return buffer.Length; // the clock stands still; the face keeps its last frame
            }
            from = _clock;
            var to = from + buffer.Length;
            var hadEntries = _entries.Count > 0;
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                var (start, data, id) = _entries[i];
                var end = start + data.Length;
                if (end <= from)
                {
                    _entries.RemoveAt(i);
                    continue;
                }
                if (start >= to) continue;
                var a = Math.Max(start, from);
                var b = Math.Min(end, to);
                if (b - a > bestOverlap)
                {
                    bestOverlap = b - a;
                    heardId = id;
                }
                var src = data.AsSpan((int)(a - start), (int)(b - a));
                var dst = buffer.Slice((int)(a - from), (int)(b - a));
                for (var k = 0; k < src.Length; k++) dst[k] += src[k];
                if (end <= to) _entries.RemoveAt(i);
            }
            if (_ducked || _duckGain < 1) ApplyDuck(buffer);
            Levels.Add(buffer);
            _clock = to;
            becameIdle = hadEntries && _entries.Count == 0;
        }
        Tap?.OnBlock(from, buffer, sampleRate, heardId, bestOverlap > 0);
        if (becameIdle) Idle?.Invoke();
        return buffer.Length;
    }
}
