namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>Per-chunk processing for gapless TTS playback (port of the web UI's
/// <c>trimSilence</c>, <c>loudnessGain</c> and gain ramps).</summary>
public static class AudioDsp
{
    // Each chunk is peak-normalized on its own by Voice Studio, so loudness jumps
    // by 2-3 dB between sentences. Bring every chunk to the same speech RMS.
    public const double TargetRmsDb = -16;
    public const double MaxGainDb = 6;
    // Short gain ramps at each chunk's edges, so audio never jumps to or from a
    // non-zero sample (heard as a click).
    public const double FadeInS = 0.01;
    public const double FadeOutS = 0.05;

    /// <summary>Cuts leading/trailing silence, keeping a margin. The end keeps a longer margin:
    /// the last syllable fades out below the threshold, and cutting it short sounds like a click.
    /// Returns the input unchanged when nothing is trimmed or everything is silent.</summary>
    public static float[] TrimSilence(float[] data, int sampleRate,
        float threshold = 0.01f, double startMarginS = 0.03, double endMarginS = 0.15)
    {
        int a = 0, b = data.Length;
        while (a < b && Math.Abs(data[a]) < threshold) a++;
        while (b > a && Math.Abs(data[b - 1]) < threshold) b--;
        a = Math.Max(0, a - (int)Math.Round(startMarginS * sampleRate));
        b = Math.Min(data.Length, b + (int)Math.Round(endMarginS * sampleRate));
        if (b <= a || (a == 0 && b == data.Length)) return data;
        return data[a..b];
    }

    /// <summary>Gain that brings the chunk's speech (samples above the noise floor) to
    /// <see cref="TargetRmsDb"/>, limited to ±<see cref="MaxGainDb"/> and so the peak stays below 0.99.</summary>
    public static float LoudnessGain(ReadOnlySpan<float> data)
    {
        double sum = 0;
        var n = 0;
        float peak = 0;
        foreach (var s in data)
        {
            var v = Math.Abs(s);
            if (v > peak) peak = v;
            if (v > 0.02f)
            {
                sum += v * v;
                n++;
            }
        }
        if (n == 0 || peak == 0) return 1;
        var rmsDb = 10 * Math.Log10(sum / n);
        var gainDb = Math.Clamp(TargetRmsDb - rmsDb, -MaxGainDb, MaxGainDb);
        return (float)Math.Min(Math.Pow(10, gainDb / 20), 0.99 / peak);
    }

    /// <summary>Applies <paramref name="level"/> with a linear fade-in and fade-out, in place.
    /// The first and last samples end up at 0.</summary>
    public static void ApplyEnvelope(Span<float> data, int sampleRate, float level,
        double fadeInS = FadeInS, double fadeOutS = FadeOutS)
    {
        var n = data.Length;
        if (n == 0) return;
        var end = (n - 1) / (double)sampleRate;
        var holdEnd = Math.Max(fadeInS, end - fadeOutS);
        for (var i = 0; i < n; i++)
        {
            var t = i / (double)sampleRate;
            var g = Math.Min(1.0, t / fadeInS);
            if (t > holdEnd) g *= end > holdEnd ? Math.Max(0, (end - t) / (end - holdEnd)) : 0;
            data[i] *= (float)(level * g);
        }
        data[n - 1] = 0;
    }

    /// <summary>Trim + loudness levelling + fades, ready to schedule.</summary>
    public static float[] PrepareChunk(float[] samples, int sampleRate)
    {
        var trimmed = TrimSilence(samples, sampleRate);
        var output = ReferenceEquals(trimmed, samples) ? (float[])samples.Clone() : trimmed;
        ApplyEnvelope(output, sampleRate, LoudnessGain(output));
        return output;
    }
}
