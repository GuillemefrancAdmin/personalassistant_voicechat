namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>The recent loudness of what the mixer renders: RMS in dBFS over 10 ms blocks, the last second.
/// The audio thread feeds it; the capture thread asks for the loudest block of a recent window to predict how loud
/// the assistant's own voice comes back through the microphone (see <see cref="EchoEstimator"/>). Thread-safe.</summary>
public sealed class OutputLevels(int sampleRate)
{
    public const int BlockMs = 10;
    public const int Blocks = 100; // one second of history
    public const double SilenceDb = -120;

    private readonly object _lock = new();
    private readonly int _blockSamples = Math.Max(1, sampleRate * BlockMs / 1000);
    private readonly double[] _ring = Enumerable.Repeat(SilenceDb, Blocks).ToArray();
    private int _next;       // where the next finished block goes
    private int _filled;     // samples of the block in progress
    private double _sumSq;   // their sum of squares

    /// <summary>Feeds rendered samples (silence included: a paused or idle mixer lowers the history too).</summary>
    public void Add(ReadOnlySpan<float> samples)
    {
        lock (_lock)
        {
            foreach (var v in samples)
            {
                _sumSq += (double)v * v;
                if (++_filled < _blockSamples) continue;
                _ring[_next] = 10 * Math.Log10(_sumSq / _blockSamples + 1e-12);
                _next = (_next + 1) % Blocks;
                _filled = 0;
                _sumSq = 0;
            }
        }
    }

    /// <summary>The loudest finished block of the last <paramref name="windowMs"/> (dBFS; <see cref="SilenceDb"/> when none).</summary>
    public double RecentMaxDb(double windowMs)
    {
        var count = Math.Clamp((int)Math.Ceiling(windowMs / BlockMs), 1, Blocks);
        lock (_lock)
        {
            var max = SilenceDb;
            for (var i = 1; i <= count; i++)
                max = Math.Max(max, _ring[((_next - i) % Blocks + Blocks) % Blocks]);
            return max;
        }
    }

    /// <summary>Forgets the history (a new output device starts a new timeline).</summary>
    public void Clear()
    {
        lock (_lock)
        {
            Array.Fill(_ring, SilenceDb);
            _filled = 0;
            _sumSq = 0;
        }
    }
}
