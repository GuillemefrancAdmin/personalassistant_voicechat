using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Skipped when the speaker model hasn't been downloaded (deploy\speaker-model\download.ps1).</summary>
public sealed class ModelFactAttribute : FactAttribute
{
    public ModelFactAttribute()
    {
        if (SpeakerFixtures.ModelPath is null) Skip = "speaker model not downloaded";
    }
}

internal static class SpeakerFixtures
{
    public const string ModelFile = "wespeaker_en_voxceleb_resnet34_LM.onnx";

    public static string? ModelPath
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                var path = Path.Combine(dir.FullName, "models", "speaker", ModelFile);
                if (File.Exists(path)) return path;
            }
            return null;
        }
    }

    /// <summary>A voiced-like tone: a fundamental and harmonics with a slow amplitude wobble.</summary>
    public static float[] Tone(double seconds, double f0 = 150, double amplitude = 0.3)
    {
        var n = (int)(seconds * 16000);
        var x = new float[n];
        for (var i = 0; i < n; i++)
        {
            var t = i / 16000.0;
            var v = Math.Sin(2 * Math.PI * f0 * t) + 0.5 * Math.Sin(2 * Math.PI * 2 * f0 * t) + 0.25 * Math.Sin(2 * Math.PI * 3 * f0 * t);
            x[i] = (float)(amplitude * v / 1.75 * (1 + 0.4 * Math.Sin(2 * Math.PI * 3 * t)));
        }
        return x;
    }

    public static byte[] Wav(params float[][] parts) =>
        WavEncoder.Encode16BitMono(parts.SelectMany(p => p).ToArray(), 16000);

    public static float[] Silence(double seconds) => new float[(int)(seconds * 16000)];
}

/// <summary>onnxruntime allows one speaker model per process: tests that load it share this collection and run one at a time.</summary>
[CollectionDefinition(SpeakerModelCollection.Name, DisableParallelization = true)]
public sealed class SpeakerModelCollection
{
    public const string Name = "SpeakerModel";
}

[Collection(SpeakerModelCollection.Name)]
public class SpeakerEmbedderTests
{
    [Fact]
    public void Silence_around_the_speech_is_not_counted()
    {
        var wav = SpeakerFixtures.Wav(SpeakerFixtures.Silence(2), SpeakerFixtures.Tone(1.5), SpeakerFixtures.Silence(0.5));
        var (samples, ms) = SpeakerAudio.Prepare(wav);
        Assert.InRange(ms, 1450, 1550);
        Assert.InRange(samples.Length, 23200, 24800);
    }

    [Fact]
    public void Thirty_seconds_are_cut_to_ten()
    {
        var (samples, ms) = SpeakerAudio.Prepare(SpeakerFixtures.Wav(SpeakerFixtures.Tone(30)));
        Assert.Equal(160000, samples.Length);
        Assert.Equal(10000, ms);
    }

    [Fact]
    public void Silent_recording_has_no_speech()
    {
        var (samples, ms) = SpeakerAudio.Prepare(SpeakerFixtures.Wav(SpeakerFixtures.Silence(2)));
        Assert.Empty(samples);
        Assert.Equal(0, ms);
    }

    [Fact]
    public void Decode_round_trips_the_wav_encoder()
    {
        var tone = SpeakerFixtures.Tone(0.5);
        var decoded = SpeakerAudio.Decode(SpeakerFixtures.Wav(tone));
        Assert.Equal(tone.Length, decoded.Length);
        Assert.Equal(tone[1000], decoded[1000], 3);
    }

    [Fact]
    public void Cosine_and_normalize()
    {
        var v = VectorMath.Normalize([3f, 4f]);
        Assert.Equal(1.0, Math.Sqrt(v.Sum(x => (double)x * x)), 5);
        Assert.Equal(1.0, VectorMath.Cosine(v, [6f, 8f]), 5);
        Assert.Equal(0.0, VectorMath.Cosine([1f, 0f], [0f, 1f]), 5);
        Assert.Equal(0.0, VectorMath.Cosine([1f], [1f, 0f]));
    }

    [ModelFact]
    public void Same_clip_twice_gives_the_same_unit_vector()
    {
        using var embedder = new SpeakerEmbedder(SpeakerFixtures.ModelPath!);
        var wav = SpeakerFixtures.Wav(SpeakerFixtures.Silence(0.5), SpeakerFixtures.Tone(3));
        var a = embedder.Embed(wav);
        var b = embedder.Embed(wav);
        Assert.Equal(256, a.Vector.Length);
        Assert.Equal(256, embedder.Dim);
        Assert.Equal(a.Vector, b.Vector);
        Assert.Equal(1.0, Math.Sqrt(a.Vector.Sum(x => (double)x * x)), 4);
    }
}
