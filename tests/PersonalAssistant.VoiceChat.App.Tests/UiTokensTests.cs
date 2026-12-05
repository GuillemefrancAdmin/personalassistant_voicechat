using System.IO;
using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>Views and styles take every colour from the theme tokens (Themes/Tokens.*.xaml), so the theme can change at
/// run time. A colour literal in a view would stay the same in the other theme.</summary>
public sealed partial class UiTokensTests
{
    private const string KeyPattern = @"x:Key=""(\w+)""";

    [GeneratedRegex("\"#[0-9A-Fa-f]{6,8}\"|>#[0-9A-Fa-f]{6,8}<")]
    private static partial Regex Literal();

    [Fact]
    public void Views_use_no_colour_literal()
    {
        var found = RepoFiles.ViewXaml()
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (f, line, n: i + 1)))
            .Where(x => Literal().IsMatch(x.line))
            .Select(x => $"{Path.GetFileName(x.f)}:{x.n} {Literal().Match(x.line).Value}")
            .ToList();
        Assert.True(found.Count == 0, "Colour literals in views (use a token from Themes/Tokens.*.xaml): " + string.Join(", ", found));
    }

    [Fact]
    public void Both_themes_define_the_same_tokens()
    {
        static HashSet<string> Keys(string theme) =>
            [.. Regex.Matches(File.ReadAllText(Path.Combine(RepoFiles.AppDirectory, "Themes", $"Tokens.{theme}.xaml")), KeyPattern)
                .Select(m => m.Groups[1].Value)];
        var dark = Keys("Dark");
        var light = Keys("Light");
        Assert.True(dark.SetEquals(light),
            $"Only in dark: {string.Join(", ", dark.Except(light))}. Only in light: {string.Join(", ", light.Except(dark))}.");
    }

    [Fact]
    public void Every_dynamic_resource_a_view_uses_is_a_token_or_a_style_key()
    {
        var defined = new HashSet<string>(
            Directory.EnumerateFiles(Path.Combine(RepoFiles.AppDirectory, "Themes"), "*.xaml")
                .SelectMany(f => Regex.Matches(File.ReadAllText(f), KeyPattern).Select(m => m.Groups[1].Value)));
        var missing = RepoFiles.ViewXaml()
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\{DynamicResource (\w+)\}").Select(m => (f, key: m.Groups[1].Value)))
            .Where(x => !defined.Contains(x.key))
            .Select(x => $"{Path.GetFileName(x.f)}: {x.key}")
            .Distinct().ToList();
        Assert.True(missing.Count == 0, "DynamicResource keys that no theme file defines: " + string.Join(", ", missing));
    }
}
