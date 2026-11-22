using System.Buffers.Binary;

namespace PersonalAssistant.VoiceChat.Core.Audio;

/// <summary>A WAV file the app cannot use; the message says why.</summary>
public sealed class WavFormatException(string message) : Exception(message);

/// <summary>Reads WAV files sent through the local control point: RIFF PCM 16-bit or IEEE float 32-bit
/// (plain or WAVE_FORMAT_EXTENSIBLE), mono or stereo, 16 kHz or more, at most <see cref="MaxSeconds"/>.</summary>
public static class WavDecoder
{
    public const int MinSampleRate = 16000;
    public const double MaxSeconds = 60;

    /// <summary>The samples, downmixed to mono, and their rate.</summary>
    public static (float[] Mono, int SampleRate) Decode(ReadOnlySpan<byte> wav, double maxSeconds = MaxSeconds)
    {
        if (wav.Length < 12 || !wav[..4].SequenceEqual("RIFF"u8) || !wav[8..12].SequenceEqual("WAVE"u8))
            throw new WavFormatException("Not a WAV file (no RIFF/WAVE header).");
        int? format = null, channels = null, rate = null, bits = null;
        ReadOnlySpan<byte> data = default;
        var found = false;
        var pos = 12;
        while (pos + 8 <= wav.Length)
        {
            var id = wav.Slice(pos, 4);
            var size = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(wav.Slice(pos + 4, 4)), (uint)(wav.Length - pos - 8));
            var body = wav.Slice(pos + 8, size);
            if (id.SequenceEqual("fmt "u8) && size >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(body);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
                rate = (int)BinaryPrimitives.ReadUInt32LittleEndian(body[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(body[14..]);
                if (format == 0xFFFE && size >= 26) format = BinaryPrimitives.ReadUInt16LittleEndian(body[24..]); // sub-format
            }
            else if (id.SequenceEqual("data"u8))
            {
                data = body;
                found = true;
            }
            pos += 8 + size + (size & 1);
        }
        if (format is null) throw new WavFormatException("The WAV file has no format chunk.");
        if (!found) throw new WavFormatException("The WAV file has no data chunk.");
        var pcm16 = format == 1 && bits == 16;
        var float32 = format == 3 && bits == 32;
        if (!pcm16 && !float32)
            throw new WavFormatException($"Unsupported WAV encoding (format {format}, {bits} bits): use PCM 16-bit or float 32-bit.");
        if (channels is not (1 or 2)) throw new WavFormatException($"Unsupported channel count {channels}: use mono or stereo.");
        if (rate < MinSampleRate) throw new WavFormatException($"Sample rate {rate} Hz is too low: use {MinSampleRate} Hz or more.");

        var bytesPerSample = bits!.Value / 8;
        var count = data.Length / bytesPerSample;
        var frames = count / channels!.Value;
        if (frames > maxSeconds * rate!.Value)
            throw new WavFormatException($"The recording is {frames / (double)rate:0.0} s long: at most {maxSeconds:0} s.");
        if (frames == 0) throw new WavFormatException("The WAV file has no samples.");

        var interleaved = new float[frames * channels.Value];
        for (var i = 0; i < interleaved.Length; i++)
        {
            var at = data.Slice(i * bytesPerSample, bytesPerSample);
            interleaved[i] = pcm16
                ? BinaryPrimitives.ReadInt16LittleEndian(at) / 32768f
                : BinaryPrimitives.ReadSingleLittleEndian(at);
        }
        var mono = channels == 1 ? interleaved : Resampler.Downmix(interleaved, channels.Value);
        return (mono, rate.Value);
    }

    /// <summary>Cuts audio into microphone-sized frames at <paramref name="toRate"/>, followed by
    /// <paramref name="trailingSilenceS"/> of silence (so a voice detector sees the pause).</summary>
    public static List<float[]> ToFrames(float[] mono, int fromRate, int toRate, int frameSize, double trailingSilenceS)
    {
        var samples = fromRate == toRate ? mono : Resampler.Resample(mono, fromRate, toRate);
        var silence = (int)(trailingSilenceS * toRate);
        var total = samples.Length + silence;
        var frames = new List<float[]>((total + frameSize - 1) / frameSize);
        for (var start = 0; start < total; start += frameSize)
        {
            var frame = new float[frameSize];
            var n = Math.Clamp(samples.Length - start, 0, frameSize);
            if (n > 0) Array.Copy(samples, start, frame, 0, n);
            frames.Add(frame);
        }
        return frames;
    }
}
