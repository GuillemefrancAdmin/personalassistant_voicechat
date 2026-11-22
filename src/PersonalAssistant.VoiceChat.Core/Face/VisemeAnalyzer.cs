namespace PersonalAssistant.VoiceChat.Core.Face;

/// <summary>A mouth shape of the animated face.</summary>
public enum Viseme { Closed, A, E, I, O, U, FV }

/// <summary>One 10 ms analysis frame: the mouth shape and how open it is (0..1).
/// <paramref name="EndOffset"/> is the index in the block just after the frame's last sample.</summary>
public readonly record struct VisemeFrame(int EndOffset, Viseme Shape, float Openness);

/// <summary>Chooses a mouth shape for every 10 ms of audio from its loudness, the share of its energy in
/// three bands (below ~800 Hz, ~800-2500 Hz, above ~3500 Hz) and its zero-crossing rate. Cheap enough for the
/// audio thread (a few operations per sample, no FFT, no allocation) and independent of voice and language.
/// A shape is shown for at least 40 ms and only replaced by one seen in two frames in a row, so a click or a
/// breath does not flicker the mouth. Streaming: blocks of any size can be fed one after another.</summary>
public sealed class VisemeAnalyzer
{
    public const int FrameMs = 10;
    /// <summary>A shape stays at least this many frames before another replaces it.</summary>
    public const int MinHoldFrames = 4;
    /// <summary>A different shape must be seen this many frames in a row to replace the current one.</summary>
    public const int ConfirmFrames = 2;

    private const float SilenceRms = 0.002f;   // about -54 dBFS: nothing is being said
    private const float DipRatio = 0.03f;      // 30 dB under the recent peak: a pause between sounds
    private const float PeakDecay = 0.98f;     // per frame, about -17 dB per second

    private readonly int _frameSamples;
    private readonly float _aLow, _aMid, _aHigh;
    private float _lpLow, _lpMid, _lpHigh;     // one-pole low-pass states at 800, 2500, 3500 Hz
    private float _prev;

    private int _count;
    private double _sumAll, _sumLow, _sumMid, _sumHigh;
    private int _crossings;

    private float _peak;
    private float _openness;
    private Viseme _shape = Viseme.Closed;
    private int _held = MinHoldFrames; // nothing shown yet: the first sound may open the mouth at once
    private Viseme _candidate = Viseme.Closed;
    private int _candidateRun;

    public VisemeAnalyzer(int sampleRate)
    {
        SampleRate = sampleRate;
        _frameSamples = sampleRate * FrameMs / 1000;
        _aLow = Coefficient(800, sampleRate);
        _aMid = Coefficient(2500, sampleRate);
        _aHigh = Coefficient(3500, sampleRate);
    }

    public int SampleRate { get; }
    public int FrameSamples => _frameSamples;

    private static float Coefficient(double cutoffHz, int rate) => (float)(1 - Math.Exp(-2 * Math.PI * cutoffHz / rate));

    public void Reset()
    {
        _lpLow = _lpMid = _lpHigh = _prev = 0;
        StartFrame();
        _peak = _openness = 0;
        _shape = _candidate = Viseme.Closed;
        _held = MinHoldFrames;
        _candidateRun = 0;
    }

    /// <summary>Feeds samples and writes one <see cref="VisemeFrame"/> into <paramref name="output"/> each time
    /// 10 ms are complete. Returns how many were written.</summary>
    public int Process(ReadOnlySpan<float> block, Span<VisemeFrame> output) => Process(block, output, out _);

    /// <summary>As above. Stops as soon as <paramref name="output"/> is full; <paramref name="consumed"/> is how
    /// many samples were used, so the caller feeds the rest in a later call.</summary>
    public int Process(ReadOnlySpan<float> block, Span<VisemeFrame> output, out int consumed)
    {
        var written = 0;
        consumed = 0;
        for (var i = 0; i < block.Length; i++)
        {
            var x = block[i];
            _lpLow += _aLow * (x - _lpLow);
            _lpMid += _aMid * (x - _lpMid);
            _lpHigh += _aHigh * (x - _lpHigh);
            var low = _lpLow;
            var mid = _lpMid - _lpLow;
            var high = x - _lpHigh;
            _sumAll += x * x;
            _sumLow += low * low;
            _sumMid += mid * mid;
            _sumHigh += high * high;
            if ((x >= 0) != (_prev >= 0)) _crossings++;
            _prev = x;
            consumed = i + 1;
            if (++_count < _frameSamples) continue;

            var shape = Decide();
            output[written++] = new VisemeFrame(i + 1, shape, shape == Viseme.Closed ? 0 : _openness);
            StartFrame();
            if (written == output.Length) break;
        }
        return written;
    }

    private void StartFrame()
    {
        _count = _crossings = 0;
        _sumAll = _sumLow = _sumMid = _sumHigh = 0;
    }

    private Viseme Decide()
    {
        var rms = (float)Math.Sqrt(_sumAll / _frameSamples);
        _peak = Math.Max(rms, _peak * PeakDecay);
        var ratio = _peak > 0 ? rms / _peak : 0;

        Viseme candidate;
        if (rms < SilenceRms || ratio < DipRatio)
        {
            candidate = Viseme.Closed;
        }
        else
        {
            var total = _sumLow + _sumMid + _sumHigh;
            var fl = total > 0 ? _sumLow / total : 0;
            var fh = total > 0 ? _sumHigh / total : 0;
            // Dominant frequency estimate: half the zero crossings per second.
            var zcrHz = _crossings * 0.5 * 1000.0 / FrameMs;
            if (fh > 0.5 && zcrHz > 3500) candidate = Viseme.FV;
            else if (fl >= 0.7) candidate = ratio > 0.5 ? Viseme.O : Viseme.U;
            else if (fh >= 0.35) candidate = ratio > 0.5 ? Viseme.E : Viseme.I;
            else candidate = Viseme.A;
        }

        // Openness follows the level: quick to open, slower to close.
        var target = candidate == Viseme.Closed ? 0 : Math.Clamp(0.25f + 0.75f * ratio, 0f, 1f);
        _openness += (target - _openness) * (target > _openness ? 0.6f : 0.3f);

        // Hold and confirm.
        _held++;
        if (candidate == _shape)
        {
            _candidateRun = 0;
        }
        else
        {
            _candidateRun = candidate == _candidate ? _candidateRun + 1 : 1;
            _candidate = candidate;
            if (_candidateRun >= ConfirmFrames && _held >= MinHoldFrames)
            {
                _shape = candidate;
                _held = 0;
                _candidateRun = 0;
            }
        }
        return _shape;
    }
}
