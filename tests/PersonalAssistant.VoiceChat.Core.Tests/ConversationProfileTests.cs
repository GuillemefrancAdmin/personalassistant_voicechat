using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Tests;

/// <summary>Profiles made from what a person said in the conversation: the print kept with each recognition, the
/// profile built from prints of any length, and its refinement by later clear recognitions.</summary>
public class ConversationProfileTests
{
    private static byte[] Speech(double seconds, double f0 = 100) => SpeakerFixtures.Wav(SpeakerFixtures.Tone(seconds, f0));

    private static (SpeakerIdentifier Id, SpeakerProfileStore Store, FakeEmbedder Fake, TempDir Dir) Make(double threshold = 0.8)
    {
        var dir = new TempDir();
        var fake = new FakeEmbedder();
        var store = new SpeakerProfileStore(dir.File("s.json"), "m.onnx", 3);
        return (new SpeakerIdentifier(fake, store, threshold, 1000), store, fake, dir);
    }

    [Fact]
    public void Identify_keeps_the_print_on_known_and_unknown_results_but_not_on_short_ones()
    {
        var (id, store, fake, dir) = Make();
        using var _d = dir;
        store.Add("François", [1, 0, 0]);
        fake.Vector = _ => [1, 0, 0];
        var known = id.Identify(Speech(2));
        Assert.True(known.Known);
        Assert.Equal([1f, 0f, 0f], known.Embedding!);
        Assert.True(known.SpeechMs > 1500);

        fake.Vector = _ => [0, 1, 0];
        var unknown = id.Identify(Speech(2));
        Assert.False(unknown.Known);
        Assert.NotNull(unknown.Embedding);

        Assert.Null(id.Identify(Speech(0.5)).Embedding);
    }

    [Fact]
    public void Embed_returns_null_below_the_minimum_speech()
    {
        var (id, _, _, dir) = Make();
        using var _d = dir;
        Assert.Null(id.Embed(Speech(0.5)));
        Assert.NotNull(id.Embed(Speech(0.5), minSpeechMs: 200));
        Assert.NotNull(id.Embed(Speech(2)));
    }

    [Fact]
    public void EnrollFrom_weights_by_speech_and_marks_the_source()
    {
        var (id, store, _, dir) = Make();
        using var _d = dir;
        var p = id.EnrollFrom("Marie", [new SpeakerEmbedding([1, 0, 0], 3000), new SpeakerEmbedding([0, 1, 0], 1000)]);
        Assert.Equal(SpeakerProfile.ConversationSource, p.Source);
        Assert.Equal(2, p.Samples);
        Assert.True(p.Embedding[0] > p.Embedding[1] * 2.9);
        Assert.Equal(1.0, Math.Sqrt(p.Embedding.Sum(v => v * v)), 3);

        var reloaded = new SpeakerProfileStore(dir.File("s.json"), "m.onnx", 3);
        Assert.Equal(SpeakerProfile.ConversationSource, reloaded.Profiles.Single().Source);
    }

    [Fact]
    public void EnrollFrom_refuses_too_little_speech_and_a_used_name()
    {
        var (id, store, _, dir) = Make();
        using var _d = dir;
        Assert.Throws<InvalidOperationException>(() => id.EnrollFrom("Marie", [new SpeakerEmbedding([1, 0, 0], 2500)]));
        Assert.Throws<InvalidOperationException>(() => id.EnrollFrom("Marie", []));
        store.Add("Marie", [0, 1, 0]);
        Assert.Throws<SpeakerProfileException>(() => id.EnrollFrom("marie", [new SpeakerEmbedding([1, 0, 0], 4000)]));
        Assert.Single(store.Profiles);
    }

    [Fact]
    public void A_sentence_profile_is_saved_without_a_source_field()
    {
        using var dir = new TempDir();
        var path = dir.File("s.json");
        new SpeakerProfileStore(path, "m.onnx", 3).Add("François", [1, 0, 0]);
        Assert.DoesNotContain("source", File.ReadAllText(path));
        Assert.Null(new SpeakerProfileStore(path, "m.onnx", 3).Profiles.Single().Source);
    }

    [Fact]
    public void A_clear_match_refines_a_conversation_profile()
    {
        var (id, store, fake, dir) = Make(threshold: 0.5);
        using var _d = dir;
        var p = id.EnrollFrom("Marie", [new SpeakerEmbedding([1, 0, 0], 4000)]);
        fake.Vector = _ => [1, 0.1f, 0]; // cosine 0.995: well above 0.7
        var r = id.Identify(Speech(3));
        Assert.True(id.ShouldRefine(r));
        var refined = id.Refine(r)!;
        Assert.Equal(2, refined.Samples);
        Assert.NotEqual(p.Embedding, refined.Embedding);
        Assert.Equal(2, new SpeakerProfileStore(dir.File("s.json"), "m.onnx", 3).Profiles.Single().Samples);
    }

    [Fact]
    public void A_close_call_or_a_short_recording_does_not_refine()
    {
        var (id, _, fake, dir) = Make(threshold: 0.5);
        using var _d = dir;
        id.EnrollFrom("Marie", [new SpeakerEmbedding([1, 0, 0], 4000)]);
        fake.Vector = _ => [1, 1.2f, 0]; // cosine 0.640: known, but under 0.7
        var close = id.Identify(Speech(3));
        Assert.True(close.Known);
        Assert.False(id.ShouldRefine(close));
        Assert.Null(id.Refine(close));

        fake.Vector = _ => [1, 0, 0];
        Assert.False(id.ShouldRefine(id.Identify(Speech(1.5)))); // under 2 s of speech
    }

    [Fact]
    public void Refinement_stops_at_the_cap()
    {
        var (id, store, fake, dir) = Make();
        using var _d = dir;
        var p = id.EnrollFrom("Marie", [new SpeakerEmbedding([1, 0, 0], 4000)]);
        fake.Vector = _ => [1, 0, 0];
        for (var i = 0; i < 20; i++) id.Refine(id.Identify(Speech(3)));
        Assert.Equal(SpeakerIdentifier.RefineMaxSamples, store.Profiles.Single().Samples);
        Assert.False(id.ShouldRefine(id.Identify(Speech(3))));
        Assert.Equal(p.Id, store.Profiles.Single().Id);
    }

    [Fact]
    public void A_sentence_profile_is_never_refined()
    {
        var (id, store, fake, dir) = Make();
        using var _d = dir;
        var p = store.Add("François", [1, 0, 0]);
        fake.Vector = _ => [1, 0.1f, 0];
        var r = id.Identify(Speech(3));
        Assert.True(r.Known);
        Assert.False(id.ShouldRefine(r));
        Assert.Equal(p.Embedding, store.Profiles.Single().Embedding);
    }
}
