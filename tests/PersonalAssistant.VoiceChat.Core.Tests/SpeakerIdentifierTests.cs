using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>A fake model: the vector depends on the recording's tone frequency (its "voice"), so tests can
/// build voices at known angles from each other without the real model.</summary>
internal sealed class FakeEmbedder : ISpeakerEmbedder
{
    public int Dim => 3;
    public string ModelName => "m.onnx";
    public Func<byte[], float[]> Vector { get; set; } = _ => [1, 0, 0];
    public TimeSpan Delay { get; set; }
    public Exception? Throw { get; set; }
    public int Calls { get; private set; }

    public SpeakerEmbedding Embed(byte[] wav)
    {
        Calls++;
        if (Delay > TimeSpan.Zero) Thread.Sleep(Delay);
        if (Throw is not null) throw Throw;
        return new SpeakerEmbedding(VectorMath.Normalize(Vector(wav)), SpeakerAudio.Prepare(wav).SpeechMs);
    }
}

public class SpeakerIdentifierTests
{
    private static byte[] Speech(double seconds, double f0 = 150) => SpeakerFixtures.Wav(SpeakerFixtures.Tone(seconds, f0));

    /// <summary>The voice is the tone frequency: 100 Hz -> (1,0,0), 200 Hz -> (0,1,0), 150 Hz -> in between.</summary>
    private static float[] ByTone(byte[] wav)
    {
        var s = SpeakerAudio.Decode(wav);
        var crossings = 0;
        for (var i = 1; i < s.Length; i++) if (s[i - 1] < 0 && s[i] >= 0) crossings++;
        var f = crossings / (s.Length / 16000.0);
        return f < 125 ? [1, 0, 0] : f > 175 ? [0, 1, 0] : [1, 1, 0];
    }

    private static (SpeakerIdentifier Id, FakeEmbedder Fake, TempDir Dir) Make(double threshold = 0.8, int minMs = 1000)
    {
        var dir = new TempDir();
        var fake = new FakeEmbedder { Vector = ByTone };
        var store = new SpeakerProfileStore(dir.File("s.json"), "m.onnx", 3);
        store.Add("François", [1, 0, 0]);
        store.Add("Marie", [0, 1, 0]);
        return (new SpeakerIdentifier(fake, store, threshold, minMs), fake, dir);
    }

    [Fact]
    public void Best_of_two_profiles_is_chosen()
    {
        var (id, _, dir) = Make();
        using var _d = dir;
        var r = id.Identify(Speech(2, 100));
        Assert.Equal("François", r.Name);
        Assert.Equal(1.0, r.Score!.Value, 3);
        Assert.Equal("Marie", id.Identify(Speech(2, 200)).Name);
    }

    [Fact]
    public void Score_below_the_threshold_gives_unknown_but_keeps_the_score()
    {
        var (id, _, dir) = Make(threshold: 0.8);
        using var _d = dir;
        var r = id.Identify(Speech(2, 150)); // cosine 0.707 with both
        Assert.False(r.Known);
        Assert.Null(r.Name);
        Assert.Equal(0.707, r.Score!.Value, 3);
        Assert.Null(r.Error);
        Assert.Null(r.Skipped);
    }

    [Fact]
    public void Threshold_is_inclusive_and_compares_the_unrounded_score()
    {
        // The real cosine is 0.70710678.
        var (below, _, dir) = Make(threshold: 0.7072);
        using var _d = dir;
        Assert.False(below.Identify(Speech(2, 150)).Known);
        var (atIt, _, dir2) = Make(threshold: 0.7071);
        using var _d2 = dir2;
        Assert.True(atIt.Identify(Speech(2, 150)).Known);
    }

    [Fact]
    public void Short_recording_is_skipped_without_running_the_model()
    {
        var (id, fake, dir) = Make();
        using var _d = dir;
        var r = id.Identify(Speech(0.5, 100));
        Assert.Equal("short", r.Skipped);
        Assert.False(r.Known);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void Embedder_failure_gives_unknown_with_the_error()
    {
        var (id, fake, dir) = Make();
        using var _d = dir;
        fake.Throw = new InvalidOperationException("boom");
        var r = id.Identify(Speech(2, 100));
        Assert.False(r.Known);
        Assert.Equal("boom", r.Error);
    }

    [Fact]
    public void Missing_embedder_reports_unavailable()
    {
        using var dir = new TempDir();
        var id = new SpeakerIdentifier(null, null, 0.5, 1000, unavailable: "modèle introuvable");
        var r = id.Identify(Speech(2));
        Assert.Equal("modèle introuvable", r.Error);
        Assert.False(id.Available);
        Assert.False(id.HasProfiles);
    }

    [Fact]
    public void No_profiles_means_nothing_to_identify()
    {
        using var dir = new TempDir();
        var fake = new FakeEmbedder();
        var id = new SpeakerIdentifier(fake, new SpeakerProfileStore(dir.File("s.json"), "m.onnx", 3), 0.5, 1000);
        Assert.Equal("no-profiles", id.Identify(Speech(2)).Skipped);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void Profiles_from_another_model_are_reported()
    {
        using var dir = new TempDir();
        new SpeakerProfileStore(dir.File("s.json"), "other.onnx", 3).Add("François", [1, 0, 0]);
        var id = new SpeakerIdentifier(new FakeEmbedder(), new SpeakerProfileStore(dir.File("s.json"), "m.onnx", 3), 0.5, 1000);
        Assert.Contains("autre modèle", id.Identify(Speech(2)).Error);
    }

    [Fact]
    public void Enrolment_with_a_too_short_recording_reports_its_number_and_saves_nothing()
    {
        var (id, _, dir) = Make();
        using var _d = dir;
        var result = id.Enroll("Luc", [Speech(3), Speech(1, 100), Speech(3)]);
        Assert.Null(result.Profile);
        Assert.Equal([2], result.TooShort);
        Assert.Equal(2, id.Store!.Profiles.Count);

        var again = id.Enroll("Luc", [Speech(1), Speech(1), Speech(3)]);
        Assert.Equal([1, 2], again.TooShort);
    }

    [Fact]
    public void Saved_voice_print_is_the_normalised_mean_of_the_three()
    {
        var (id, fake, dir) = Make();
        using var _d = dir;
        float[][] vectors = [[1, 0, 0], [0, 1, 0], [0, 0, 1]];
        var i = 0;
        fake.Vector = _ => vectors[i++];
        var result = id.Enroll("Luc", [Speech(3), Speech(3), Speech(3)]);
        var expected = (float)(1 / Math.Sqrt(3));
        Assert.Equal([expected, expected, expected], result.Profile!.Embedding, new FloatComparer());
        Assert.Equal(3, result.Profile.Samples);
        Assert.Equal("Luc", id.Store!.Profiles[^1].Name);
    }

    [Fact]
    public void Enrolment_checks_the_name_before_any_work()
    {
        var (id, fake, dir) = Make();
        using var _d = dir;
        Assert.Equal(ProfileError.DuplicateName,
            Assert.Throws<SpeakerProfileException>(() => id.Enroll("francois", [Speech(3), Speech(3), Speech(3)])).Error);
        Assert.Equal(ProfileError.EmptyName,
            Assert.Throws<SpeakerProfileException>(() => id.Enroll(" ", [Speech(3), Speech(3), Speech(3)])).Error);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void A_new_profile_is_recognised_right_away()
    {
        var (id, fake, dir) = Make();
        using var _d = dir;
        fake.Vector = _ => [0, 0, 1];
        id.Enroll("Luc", [Speech(3), Speech(3), Speech(3)]);
        Assert.Equal("Luc", id.Identify(Speech(2)).Name);
    }

    private sealed class FloatComparer : IEqualityComparer<float>
    {
        public bool Equals(float x, float y) => Math.Abs(x - y) < 1e-4;
        public int GetHashCode(float obj) => 0;
    }
}
