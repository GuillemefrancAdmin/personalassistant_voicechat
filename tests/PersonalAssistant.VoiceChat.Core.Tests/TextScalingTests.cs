using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class TextScalingTests
{
    [Theory]
    [InlineData(null, 1.0)]   // the setting was never changed
    [InlineData(100, 1.0)]
    [InlineData(150, 1.5)]
    [InlineData(225, 2.25)]
    [InlineData(300, 2.25)]   // beyond what Windows offers: the largest
    [InlineData(80, 1.0)]     // never below the ramp's sizes
    [InlineData(-5, 1.0)]
    public void Factor_follows_windows_text_size_within_its_limits(int? percent, double factor) =>
        Assert.Equal(factor, TextScaling.Factor(percent), 3);
}
