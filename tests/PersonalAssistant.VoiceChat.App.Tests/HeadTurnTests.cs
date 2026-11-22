using PersonalAssistant.VoiceChat.App.ViewModels;

namespace PersonalAssistant.VoiceChat.App.Tests;

public sealed class HeadTurnTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(45, 45)]
    [InlineData(180, 180)]
    [InlineData(-180, 180)]
    [InlineData(190, -170)]
    [InlineData(720, 0)]
    [InlineData(-370, -10)]
    public void Angles_wrap_into_minus_180_to_180(double angle, double expected) =>
        Assert.Equal(expected, MainViewModel.WrapDegrees(angle), 6);
}
