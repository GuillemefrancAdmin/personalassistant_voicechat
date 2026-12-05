using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class BackdropPolicyTests
{
    [Theory]
    [InlineData(26300, true, true)]  // Windows 11 with transparency effects
    [InlineData(22621, true, true)]  // first build that takes the backdrop
    [InlineData(26300, false, false)] // transparency effects off: solid background
    [InlineData(22000, true, false)] // early Windows 11: no system backdrop attribute
    [InlineData(19045, true, false)] // Windows 10
    public void Mica_needs_windows_11_22h2_and_transparency_effects(int build, bool transparency, bool mica) =>
        Assert.Equal(mica, BackdropPolicy.UseMica(build, transparency));
}
