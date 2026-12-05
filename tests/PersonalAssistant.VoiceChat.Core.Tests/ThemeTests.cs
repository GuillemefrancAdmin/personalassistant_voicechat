using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class ThemeTests
{
    [Theory]
    [InlineData("system", "system")]
    [InlineData(" DARK ", "dark")]
    [InlineData("Sombre", "dark")]
    [InlineData("clair", "light")]
    [InlineData("Système", "system")]
    [InlineData("systeme", "system")]
    public void Parse_accepts_ids_and_french_labels_ignoring_case_and_spaces(string typed, string id) =>
        Assert.Equal(id, ThemeChoices.Parse(typed));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("sepia")]
    public void Parse_refuses_what_names_no_choice(string? typed)
    {
        Assert.Null(ThemeChoices.Parse(typed));
        Assert.False(ThemeChoices.IsKnown(typed));
        Assert.Equal("system", ThemeChoices.Resolve(typed));
    }

    [Theory]
    [InlineData("system", false, "dark")]
    [InlineData("system", true, "light")]
    [InlineData("dark", true, "dark")]
    [InlineData("light", false, "light")]
    [InlineData("unknown", true, "light")] // unknown falls back to « système »
    public void Applied_follows_windows_only_for_the_system_choice(string choice, bool windowsUsesLight, string shown) =>
        Assert.Equal(shown, ThemeChoices.Applied(choice, windowsUsesLight));

    [Fact]
    public void Preferences_default_to_system_and_keep_a_chosen_theme_after_a_save_and_load()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pa-theme-{Guid.NewGuid():N}.json");
        try
        {
            Assert.Equal("system", UserPreferences.Load(path).Theme);
            new UserPreferences { Theme = "light" }.Save(path);
            Assert.Equal("light", UserPreferences.Load(path).Theme);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void An_unknown_stored_theme_loads_as_system_and_an_older_file_without_one_does_too()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pa-theme-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, "{\"theme\":\"sepia\"}");
            Assert.Equal("system", UserPreferences.Load(path).Theme);
            File.WriteAllText(path, "{\"relay\":true}");
            Assert.Equal("system", UserPreferences.Load(path).Theme);
        }
        finally { File.Delete(path); }
    }
}
