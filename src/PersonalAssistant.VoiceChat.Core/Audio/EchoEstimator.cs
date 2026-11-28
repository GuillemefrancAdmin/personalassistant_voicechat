namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>Learns how loud the assistant's own voice comes back through the microphone (the echo gain, in dB), so
/// speech detection can ask for a voice clearly above the expected echo while the assistant talks.
/// Each microphone frame heard while the assistant plays and nobody is speaking gives one sample:
/// the frame's level minus the loudest output block of the last <see cref="OutputWindowMs"/> (which covers the delay
/// between playing a sound and hearing it). The estimate is the 90th percentile of the last
/// <see cref="HistoryMs"/> of samples, and is known after <see cref="MinPlaybackMs"/> of playback was heard.
/// Time is the playback heard so far (the sum of the counted frames' lengths), so it needs no clock and the estimate
/// stays between answers. One instance per input/output pair; safe to feed from the capture thread while another thread
/// resets it.</summary>
public sealed class EchoEstimator
{
    public const double OutputWindowMs = 300;
    public const double HistoryMs = 10000;
    public const double MinPlaybackMs = 2000;
    public const double Percentile = 0.9;
    /// <summary>Output blocks quieter than this (dBFS) are not playing: the sample would measure room noise.</summary>
    public const double AudibleOutputDb = -60;

    private readonly object _lock = new();
    private readonly Queue<(double At, double Gain)> _samples = new();
    private double _playbackMs;
    private double? _gainDb;

    /// <summary>The learned echo gain (dB: microphone level minus output level), or null while unknown.</summary>
    public double? GainDb { get { lock (_lock) return _gainDb; } }

    /// <summary>Feeds one microphone frame. <paramref name="outputDb"/> is the loudest output block of the last
    /// <see cref="OutputWindowMs"/>; frames while speech is in progress, or when nothing audible plays, are ignored.</summary>
    public void Observe(double micDb, double outputDb, double frameMs, bool inSpeech)
    {
        if (inSpeech || outputDb < AudibleOutputDb) return; // the estimate stays as it was
        lock (_lock)
        {
            _playbackMs += frameMs;
            _samples.Enqueue((_playbackMs, micDb - outputDb));
            while (_playbackMs - _samples.Peek().At > HistoryMs) _samples.Dequeue();
            _gainDb = _playbackMs >= MinPlaybackMs ? Quantile() : null;
        }
    }

    /// <summary>The level (dBFS) at which the assistant's own voice is expected to reach the microphone for this
    /// output level, or null while the gain is unknown.</summary>
    public double? ExpectedEchoDb(double outputDb) => GainDb is { } g && outputDb >= AudibleOutputDb ? outputDb + g : null;

    /// <summary>The start threshold the echo calls for: the expected echo plus <paramref name="marginDb"/>, or null
    /// while the gain is unknown, nothing audible plays, or the margin is 0 (the rule is off).</summary>
    public double? ThresholdDb(double outputDb, double marginDb) =>
        marginDb > 0 && ExpectedEchoDb(outputDb) is { } echo ? echo + marginDb : null;

    /// <summary>Forgets everything (the input or output device changed).</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _samples.Clear();
            _playbackMs = 0;
            _gainDb = null;
        }
    }

    private double Quantile()
    {
        var sorted = _samples.Select(s => s.Gain).Order().ToArray();
        return sorted[Math.Min(sorted.Length - 1, (int)Math.Floor(sorted.Length * Percentile))];
    }
}
