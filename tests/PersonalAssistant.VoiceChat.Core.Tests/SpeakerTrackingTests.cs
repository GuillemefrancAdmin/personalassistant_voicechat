using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class SpeakerTrackingTests
{
    private static SpeakerResult Known(string id) => new(id, "N", 0.9, 10);

    [Fact]
    public void A_known_voice_becomes_the_previous_speaker() => Assert.Equal("b", SpeakerTracking.Next("a", Known("b")));

    [Fact]
    public void A_voice_that_was_compared_and_not_recognised_clears_it() =>
        Assert.Null(SpeakerTracking.Next("a", new SpeakerResult(null, null, 0.2, 10)));

    [Theory]
    [InlineData("short", null)]
    [InlineData("no-profiles", null)]
    [InlineData(null, "timeout")]
    [InlineData(null, "onnx exploded")]
    public void Skipped_or_failed_recognition_changes_nothing(string? skipped, string? error) =>
        Assert.Equal("a", SpeakerTracking.Next("a", new SpeakerResult(null, null, null, 1, skipped, error)));

    [Fact]
    public void No_recognition_changes_nothing()
    {
        Assert.Equal("a", SpeakerTracking.Next("a", null));
        Assert.Null(SpeakerTracking.Next(null, null));
    }

    [Fact]
    public void Same_speaker_twice_in_a_row_stays_the_same_id() => Assert.Equal("a", SpeakerTracking.Next("a", Known("a")));
}
