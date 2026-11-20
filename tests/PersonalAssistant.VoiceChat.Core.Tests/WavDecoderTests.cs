using System.Buffers.Binary;
using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>WAV files sent through the local control point, and their framing for the voice detection.</summary>
public class WavDecoderTests
{
    /// <summary>A RIFF WAV with the given format; samples are interleaved values in -1..1.</summary>
    private static byte[] Wav(float[] interleaved, int rate, int channels, int format = 1, int bits = 16, bool extensible = false)
    {
        var bytesPerSample = bits / 8;
        var data = new byte[interleaved.Length * bytesPerSample];
        for (var i = 0; i < interleaved.Length; i++)
        {
            if (format == 1 && bits == 16) BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i * 2), (short)Math.Round(interleaved[i] * 32767));
            else if (format == 3 && bits == 32) BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 4), interleaved[i]);
            // other encodings: zero bytes, only the header matters
        }
        var fmtSize = extensible ? 40 : 16;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(4 + 8 + fmtSize + 8 + 8 + data.Length); w.Write("WAVE"u8);
        w.Write("LIST"u8); w.Write(4); w.Write("INFO"u8); // an extra chunk before fmt, to be skipped
        w.Write("fmt "u8); w.Write(fmtSize);
        w.Write((short)(extensible ? 0xFFFE : format)); w.Write((short)channels); w.Write(rate);
        w.Write(rate * channels * bytesPerSample); w.Write((short)(channels * bytesPerSample)); w.Write((short)bits);
        if (extensible)
        {
            w.Write((short)22); w.Write((short)bits); w.Write(0); w.Write((short)format); w.Write(new byte[14]);
        }
        w.Write("data"u8); w.Write(data.Length); w.Write(data);
        return ms.ToArray();
    }

    private static float[] Tone(int rate, double seconds, float amp = 0.5f, double hz = 440) =>
        Enumerable.Range(0, (int)(rate * seconds)).Select(i => (float)(amp * Math.Sin(2 * Math.PI * hz * i / rate))).ToArray();

    [Fact]
    public void Reads_16_bit_mono()
    {
        var (mono, rate) = WavDecoder.Decode(Wav([0f, 0.5f, -0.5f, 1f], 16000, 1));
        Assert.Equal(16000, rate);
        Assert.Equal(4, mono.Length);
        Assert.Equal(0.5f, mono[1], 3);
        Assert.Equal(-0.5f, mono[2], 3);
    }

    [Fact]
    public void Downmixes_stereo_float_and_extensible()
    {
        var (mono, rate) = WavDecoder.Decode(Wav([0.2f, 0.6f, -1f, 1f], 48000, 2, format: 3, bits: 32));
        Assert.Equal(48000, rate);
        Assert.Equal([0.4f, 0f], mono);
        var (ext, _) = WavDecoder.Decode(Wav([0.25f, 0.25f], 44100, 1, format: 3, bits: 32, extensible: true));
        Assert.Equal([0.25f, 0.25f], ext);
    }

    [Theory]
    [InlineData(8000, 1, 1, 16, "too low")]
    [InlineData(16000, 3, 1, 16, "channel")]
    [InlineData(16000, 1, 1, 8, "Unsupported WAV encoding")]
    [InlineData(16000, 1, 3, 64, "Unsupported WAV encoding")]
    public void Refuses_formats_it_cannot_use(int rate, int channels, int format, int bits, string reason)
    {
        var wav = Wav(new float[channels * 4], rate, channels, format: format == 3 && bits == 64 ? 3 : format, bits: bits);
        var e = Assert.Throws<WavFormatException>(() => WavDecoder.Decode(wav));
        Assert.Contains(reason, e.Message);
    }

    [Fact]
    public void Refuses_malformed_and_too_long_files()
    {
        Assert.Throws<WavFormatException>(() => WavDecoder.Decode("not a wav file at all"u8));
        Assert.Contains("60 s", Assert.Throws<WavFormatException>(() => WavDecoder.Decode(Wav(new float[16000 * 61], 16000, 1))).Message);
        var noData = Wav([0.1f], 16000, 1)[..^10];
        Assert.Throws<WavFormatException>(() => WavDecoder.Decode(noData[..44]));
    }

    [Fact]
    public void Frames_are_resampled_cut_and_followed_by_silence()
    {
        var frames = WavDecoder.ToFrames(Tone(16000, 1), 16000, 48000, 1024, trailingSilenceS: 1.5);
        Assert.All(frames, f => Assert.Equal(1024, f.Length));
        Assert.Equal((int)Math.Ceiling((48000 + 72000) / 1024.0), frames.Count);
        Assert.True(VoiceActivityDetector.LevelDb(frames[10]) > -20);
        Assert.Equal(0f, frames[^1].Max(Math.Abs));
    }

    [Fact]
    public void Injected_frames_drive_the_detector_like_the_clip_itself()
    {
        // 1 s of quiet room, 2 s of "speech", then the clip ends: fed directly with 1.5 s of silence after,
        // or decoded from a WAV at another rate and framed for the microphone.
        const int mic = 48000;
        var rnd = new Random(7);
        float[] Room(int n) => Enumerable.Range(0, n).Select(_ => (float)((rnd.NextDouble() - 0.5) * 0.002)).ToArray();
        var clip16k = Room(16000).Concat(Tone(16000, 2, 0.2f, 300)).ToArray();

        var direct = new VoiceActivityDetector();
        var directEvents = new List<VadEvent>();
        foreach (var f in WavDecoder.ToFrames(Resampler.Resample(clip16k, 16000, mic), mic, mic, 1024, 1.5))
            if (direct.Process(f, mic, false).Event is not VadEvent.None and var e) directEvents.Add(e);

        var (decoded, rate) = WavDecoder.Decode(Wav(clip16k, 16000, 1));
        var injected = new VoiceActivityDetector();
        var injectedEvents = new List<VadEvent>();
        foreach (var f in WavDecoder.ToFrames(decoded, rate, mic, 1024, 1.5))
            if (injected.Process(f, mic, false).Event is not VadEvent.None and var e) injectedEvents.Add(e);

        Assert.Equal([VadEvent.SpeechStarted, VadEvent.SpeechEnded], directEvents);
        Assert.Equal(directEvents, injectedEvents);
    }
}
