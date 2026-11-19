using NAudio.Dsp;

namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>Bar levels for the waveform display, computed like Web Audio's
/// <c>AnalyserNode.getByteFrequencyData</c> (FFT size 256, Blackman window, dB mapped from
/// -100..-30 dB, 0.8 time smoothing).</summary>
public sealed class Spectrum
{
    public const int FftSize = 256;
    private const int M = 8; // log2(256)
    private const double MinDb = -100, MaxDb = -30, Smoothing = 0.8;
    private readonly double[] _smoothed = new double[FftSize / 2];
    private readonly Complex[] _fft = new Complex[FftSize];

    /// <summary>Computes <paramref name="bars"/> values in 0..1 from the last <see cref="FftSize"/> samples.</summary>
    public void Compute(ReadOnlySpan<float> last256, Span<float> bars)
    {
        for (var i = 0; i < FftSize; i++)
        {
            var w = 0.42 - 0.5 * Math.Cos(2 * Math.PI * i / FftSize) + 0.08 * Math.Cos(4 * Math.PI * i / FftSize);
            _fft[i].X = i < last256.Length ? (float)(last256[i] * w) : 0;
            _fft[i].Y = 0;
        }
        FastFourierTransform.FFT(true, M, _fft); // NAudio scales the forward transform by 1/N
        for (var k = 0; k < _smoothed.Length; k++)
        {
            var mag = Math.Sqrt(_fft[k].X * _fft[k].X + _fft[k].Y * _fft[k].Y);
            _smoothed[k] = Smoothing * _smoothed[k] + (1 - Smoothing) * mag;
        }
        var step = _smoothed.Length / bars.Length;
        for (var i = 0; i < bars.Length; i++)
        {
            var db = 20 * Math.Log10(_smoothed[i * step] + 1e-12);
            bars[i] = (float)Math.Clamp((db - MinDb) / (MaxDb - MinDb), 0, 1);
        }
    }

    public void Reset() => Array.Clear(_smoothed);
}
