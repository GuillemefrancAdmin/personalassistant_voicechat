using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public class TrayTextTests
{
    private const string Name = "Personal Assistant Voicechat";

    [Fact]
    public void The_tooltip_is_the_name_then_the_state()
    {
        Assert.Equal("Personal Assistant Voicechat — à l'écoute", TrayText.Tooltip(Name, "à l'écoute"));
        Assert.Equal("Personal Assistant Voicechat — prêt", TrayText.Tooltip(Name, "  prêt  "));
    }

    [Fact]
    public void Without_a_state_it_is_the_name_alone()
    {
        Assert.Equal(Name, TrayText.Tooltip(Name, ""));
        Assert.Equal(Name, TrayText.Tooltip(Name, "   "));
    }

    [Fact]
    public void A_long_state_is_cut_to_what_windows_shows()
    {
        var tooltip = TrayText.Tooltip(Name, "une description beaucoup trop longue pour tenir dans une infobulle");
        Assert.Equal(TrayText.MaxTooltipChars, tooltip.Length);
        Assert.StartsWith("Personal Assistant Voicechat — une description", tooltip);
        Assert.EndsWith("…", tooltip);
    }

    [Fact]
    public void A_state_that_just_fits_is_not_cut()
    {
        var state = new string('x', TrayText.MaxTooltipChars - $"{Name} — ".Length);
        var tooltip = TrayText.Tooltip(Name, state);
        Assert.Equal(TrayText.MaxTooltipChars, tooltip.Length);
        Assert.DoesNotContain("…", tooltip);
    }
}
