using System.Buffers.Binary;
using NAudio.Dsp;

namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>Band-limited resampling (WDL sinc resampler) and channel downmix.</summary>
public static class Resampler
{
    public const int ModelSampleRate = 16000;

    /// <summary>Resamples mono samples from <paramref name="fromRate"/> to <paramref name="toRate"/>.</summary>
    public static float[] Resample(float[] mono, int fromRate, int toRate)
    {
        if (fromRate == toRate || mono.Length == 0) return mono;
        // Sinc mode: a proper anti-aliasing filter (the default IIR mode of
        // WdlResamplingSampleProvider lets high frequencies alias into speech).
        var resampler = new WdlResampler();
        resampler.SetMode(true, 0, true, 64, 32);
        resampler.SetFeedMode(false); // output-driven
        resampler.SetRates(fromRate, toRate);
        var expected = (int)Math.Round(mono.Length * (double)toRate / fromRate);
        var output = new float[expected];
        const int block = 2048;
        var buffer = new float[block];
        int written = 0, consumed = 0, idle = 0;
        while (written < expected && idle < 4)
        {
            var wanted = Math.Min(block, expected - written);
            var needed = resampler.ResamplePrepare(wanted, 1, out var input);
            var provided = Math.Min(needed, mono.Length - consumed);
            mono.AsSpan(consumed, provided).CopyTo(input);
            consumed += provided;
            // Past the end of the input, feeding fewer samples than needed flushes the filter.
            var got = resampler.ResampleOut(buffer, provided, wanted, 1);
            idle = got == 0 ? idle + 1 : 0;
            buffer.AsSpan(0, Math.Min(got, expected - written)).CopyTo(output.AsSpan(written));
            written += Math.Min(got, expected - written);
        }
        return written == expected ? output : output[..written];
    }

    /// <summary>Averages interleaved channels into mono.</summary>
    public static float[] Downmix(ReadOnlySpan<float> interleaved, int channels)
    {
        if (channels <= 1) return interleaved.ToArray();
        var mono = new float[interleaved.Length / channels];
        for (var i = 0; i < mono.Length; i++)
        {
            float sum = 0;
            for (var c = 0; c < channels; c++) sum += interleaved[i * channels + c];
            mono[i] = sum / channels;
        }
        return mono;
    }

    /// <summary>Concatenates mono frames recorded at <paramref name="sampleRate"/> and returns
    /// 16 kHz mono samples for the audio model.</summary>
    public static float[] To16kMono(IEnumerable<float[]> frames, int sampleRate)
    {
        var all = frames.SelectMany(f => f).ToArray();
        return Resample(all, sampleRate, ModelSampleRate);
    }
}

/// <summary>16-bit PCM mono WAV encoding (44-byte header).</summary>
public static class WavEncoder
{
    public static byte[] Encode16BitMono(ReadOnlySpan<float> samples, int sampleRate)
    {
        var n = samples.Length;
        var bytes = new byte[44 + n * 2];
        var s = bytes.AsSpan();
        "RIFF"u8.CopyTo(s);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], 36 + n * 2);
        "WAVEfmt "u8.CopyTo(s[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(s[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(s[22..], 1); // mono
        BinaryPrimitives.WriteInt32LittleEndian(s[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(s[28..], sampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[34..], 16);
        "data"u8.CopyTo(s[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[40..], n * 2);
        for (var i = 0; i < n; i++)
        {
            var v = Math.Clamp(samples[i], -1f, 1f);
            BinaryPrimitives.WriteInt16LittleEndian(s[(44 + i * 2)..], (short)(v < 0 ? v * 32768 : v * 32767));
        }
        return bytes;
    }

    /// <summary>Duration of a 16 kHz mono 16-bit WAV produced by <see cref="Encode16BitMono"/>.</summary>
    public static double DurationMs(byte[] wav, int sampleRate = Resampler.ModelSampleRate) =>
        Math.Round(Math.Max(wav.Length - 44, 0) / (sampleRate * 2.0) * 1000, 1);
}
