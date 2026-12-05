using System.IO;
using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>The views use one font family and sizes from the type ramp, in sentence case (app-appearance, « One type system »).</summary>
public sealed partial class UiTypeTests
{
    /// <summary>A start tag, over several lines.</summary>
    [GeneratedRegex(@"<(?!/|!--|\?)[\w.:]+(?:\s[^<>]*)?>", RegexOptions.Singleline)]
    private static partial Regex Tag();

    private static bool IsGlyph(string tag) =>
        Regex.IsMatch(tag, @"Segoe (Fluent Icons|MDL2 Assets)|StaticResource (NavIcon|ActivityButton)|(Text|Content)=""&#x");

    private static IEnumerable<(string File, string Tag)> Tags() =>
        RepoFiles.ViewXaml().SelectMany(f => Tag().Matches(File.ReadAllText(f)).Select(m => (Path.GetFileName(f), m.Value)));

    [Fact]
    public void Text_sizes_come_from_the_ramp_except_on_icon_glyphs()
    {
        var literal = Tags().Where(t => !IsGlyph(t.Tag) && Regex.IsMatch(t.Tag, @"FontSize=""[0-9]"))
            .Select(t => $"{t.File}: {Regex.Match(t.Tag, @"FontSize=""[0-9.]+""").Value}").Distinct().ToList();
        Assert.True(literal.Count == 0, "Literal font sizes (use FontSizeCaption, FontSizeBody, FontSizeBodyLarge, FontSizeSubtitle or FontSizeTitle): " + string.Join(", ", literal));
        var setters = RepoFiles.ViewXaml().Where(f => Regex.IsMatch(File.ReadAllText(f), @"Property=""FontSize"" Value=""[0-9]"))
            .Select(Path.GetFileName).ToList();
        // Only the glyph styles (NavIcon, ActivityButton) keep literal sizes, and they live in Styles.xaml.
        Assert.True(setters.All(f => f == "Styles.xaml"), "Literal FontSize setters outside Styles.xaml: " + string.Join(", ", setters.Where(f => f != "Styles.xaml")));
    }

    [Fact]
    public void Views_set_no_font_family_other_than_the_ui_font_the_monospace_font_and_icon_fonts()
    {
        var odd = Tags().SelectMany(t => Regex.Matches(t.Tag, @"FontFamily=""([^""]*)""").Select(m => (t.File, Family: m.Groups[1].Value)))
            .Where(x => x.Family != "{StaticResource UiFont}" && x.Family != "{StaticResource Mono}" && x.Family != "{StaticResource Display}"
                        && !x.Family.StartsWith("Segoe Fluent Icons", StringComparison.Ordinal) && x.Family != "Segoe MDL2 Assets")
            .Select(x => $"{x.File}: {x.Family}").Distinct().ToList();
        Assert.True(odd.Count == 0, "Font families outside the type system: " + string.Join(", ", odd));
        Assert.DoesNotContain(RepoFiles.ViewXaml(), f => File.ReadAllText(f).Contains("Georgia", StringComparison.Ordinal));
    }

    [Fact]
    public void Labels_are_in_sentence_case_not_all_capitals()
    {
        var caps = Tags().SelectMany(t => Regex.Matches(t.Tag, @"(?:Text|Content|Header)=""([^""{]*)""").Select(m => (t.File, Text: m.Groups[1].Value)))
            .Where(x => Regex.IsMatch(x.Text, @"\p{Lu}{4,}") && !Regex.IsMatch(x.Text, @"\p{Ll}"))
            .Select(x => $"{x.File}: {x.Text}").Distinct().ToList();
        Assert.True(caps.Count == 0, "All-capitals text (write it in sentence case): " + string.Join(", ", caps));
    }
}
