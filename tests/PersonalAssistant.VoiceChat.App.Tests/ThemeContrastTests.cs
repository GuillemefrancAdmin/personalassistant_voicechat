using System.IO;
using System.Text.RegularExpressions;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>Every text colour of each theme reaches the WCAG contrast ratio against the surfaces it is shown on: 4.5:1 for
/// text, 3:1 for glyph icons. Disabled controls are exempt. The surfaces are the window background and the translucent
/// panels, cards and banners composited over it (the opaque fallback, which is what Mica degrades to).</summary>
public sealed partial class ThemeContrastTests
{
    private const double TextRatio = 4.5;
    private const double IconRatio = 3.0;

    /// <summary>Tokens used only for glyph icons (the activity bar), held to the icon ratio.</summary>
    private static readonly HashSet<string> IconTokens = ["Ink73"];

    /// <summary>Tokens used only for disabled controls: not held to a ratio.</summary>
    private static readonly HashSet<string> DisabledTokens = ["Ink4D"];

    /// <summary>Text drawn on a coloured fill instead of on the surface: foreground token, then the fill token it sits on.</summary>
    private static readonly (string Text, string Fill)[] OnFill = [("Bg0F0F13FF", "Orange")];

    /// <summary>Translucent surfaces text is shown on, composited over each window background.</summary>
    private static readonly string[] Overlays = ["Raised66", "CardBg", "PanelBg", "Veil0A", "Veil14", "Accent1F", "Danger1A", "Warn1F", "Info1A"];

    [GeneratedRegex(@"<SolidColorBrush x:Key=""(?<key>\w+)""\s+Color=""#(?<hex>[0-9A-Fa-f]{6,8})""")]
    private static partial Regex Brush();

    [GeneratedRegex(@"<Color x:Key=""(?<key>\w+)"">#(?<hex>[0-9A-Fa-f]{6,8})</Color>")]
    private static partial Regex ColorKey();

    [GeneratedRegex(@"<LinearGradientBrush x:Key=""WindowBg""[^>]*>(?<stops>.*?)</LinearGradientBrush>", RegexOptions.Singleline)]
    private static partial Regex WindowBg();

    private readonly record struct Rgba(double R, double G, double B, double A)
    {
        public static Rgba Parse(string hex) => hex.Length == 6
            ? new(Convert.ToInt32(hex[0..2], 16), Convert.ToInt32(hex[2..4], 16), Convert.ToInt32(hex[4..6], 16), 1)
            : new(Convert.ToInt32(hex[2..4], 16), Convert.ToInt32(hex[4..6], 16), Convert.ToInt32(hex[6..8], 16), Convert.ToInt32(hex[0..2], 16) / 255.0);

        /// <summary>This colour over an opaque one.</summary>
        public Rgba Over(Rgba back) => new(R * A + back.R * (1 - A), G * A + back.G * (1 - A), B * A + back.B * (1 - A), 1);

        public double Luminance()
        {
            static double Channel(double v)
            {
                v /= 255;
                return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);
        }
    }

    private static double Ratio(Rgba text, Rgba surface)
    {
        var t = text.Over(surface).Luminance();
        var s = surface.Luminance();
        return (Math.Max(t, s) + 0.05) / (Math.Min(t, s) + 0.05);
    }

    private static Dictionary<string, Rgba> Tokens(string theme)
    {
        var xaml = File.ReadAllText(Path.Combine(RepoFiles.AppDirectory, "Themes", $"Tokens.{theme}.xaml"));
        var tokens = new Dictionary<string, Rgba>();
        foreach (Match m in Brush().Matches(xaml)) tokens[m.Groups["key"].Value] = Rgba.Parse(m.Groups["hex"].Value);
        foreach (Match m in ColorKey().Matches(xaml)) tokens.TryAdd(m.Groups["key"].Value, Rgba.Parse(m.Groups["hex"].Value));
        return tokens;
    }

    private static List<Rgba> Backgrounds(string theme)
    {
        var xaml = File.ReadAllText(Path.Combine(RepoFiles.AppDirectory, "Themes", $"Tokens.{theme}.xaml"));
        var stops = WindowBg().Match(xaml).Groups["stops"].Value;
        return [.. Regex.Matches(stops, @"Color=""#(?<hex>[0-9A-Fa-f]{6})""").Select(m => Rgba.Parse(m.Groups["hex"].Value))];
    }

    /// <summary>The tokens a view or style uses as a text colour.</summary>
    private static HashSet<string> TextTokens()
    {
        var found = new HashSet<string>();
        foreach (var file in RepoFiles.ViewXaml())
        {
            var xaml = File.ReadAllText(file);
            foreach (Match m in Regex.Matches(xaml, @"\{DynamicResource (\w+)\}"))
            {
                var start = xaml.LastIndexOf('<', m.Index);
                var element = xaml[start..(m.Index + m.Length)];
                var before = element[..^m.Length];
                var attr = Regex.Match(before, @"([\w.]+)=""$");
                var name = attr.Success ? attr.Groups[1].Value : "";
                if (name == "Value" && Regex.Match(element, @"Property=""([\w.]+)""") is { Success: true } p) name = p.Groups[1].Value;
                if (name.EndsWith("Foreground", StringComparison.Ordinal)) found.Add(m.Groups[1].Value);
            }
        }
        return found;
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Every_text_colour_reaches_its_contrast_ratio_on_the_surfaces_it_is_shown_on(string theme)
    {
        var tokens = Tokens(theme);
        var backgrounds = Backgrounds(theme);
        Assert.NotEmpty(backgrounds);
        var surfaces = new List<(string Name, Rgba Colour)>();
        foreach (var bg in backgrounds)
        {
            surfaces.Add(("window background", bg));
            foreach (var overlay in Overlays)
                if (tokens.TryGetValue(overlay, out var o)) surfaces.Add((overlay, o.Over(bg)));
        }

        var failures = new List<string>();
        foreach (var token in TextTokens().OrderBy(t => t, StringComparer.Ordinal))
        {
            if (DisabledTokens.Contains(token)) continue;
            Assert.True(tokens.TryGetValue(token, out var colour), $"{theme}: text token {token} is not defined");
            if (OnFill.FirstOrDefault(f => f.Text == token) is { Fill: { } fill })
            {
                var r = Ratio(colour, tokens[fill].Over(backgrounds[0]));
                if (r < TextRatio) failures.Add($"{token} on {fill}: {r:0.00}");
                continue;
            }
            var need = IconTokens.Contains(token) ? IconRatio : TextRatio;
            var worst = surfaces.Select(s => (s.Name, Ratio: Ratio(colour, s.Colour))).MinBy(s => s.Ratio);
            if (worst.Ratio < need) failures.Add($"{token}: {worst.Ratio:0.00} on {worst.Name} (needs {need})");
        }
        Assert.True(failures.Count == 0, $"{theme} theme text below its contrast ratio:\n  " + string.Join("\n  ", failures));
    }

    [Theory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void The_focus_ring_reaches_3_to_1_on_every_surface(string theme)
    {
        var tokens = Tokens(theme);
        Assert.True(tokens.TryGetValue("Focus", out var ring), $"{theme}: the Focus token is not defined");
        Assert.Equal(1, ring.A); // opaque: a ring must not fade into what is under it
        foreach (var bg in Backgrounds(theme))
        {
            Assert.True(Ratio(ring, bg) >= IconRatio, $"{theme}: Focus on the window background: {Ratio(ring, bg):0.00}");
            foreach (var overlay in Overlays)
                if (tokens.TryGetValue(overlay, out var o))
                    Assert.True(Ratio(ring, o.Over(bg)) >= IconRatio, $"{theme}: Focus on {overlay}: {Ratio(ring, o.Over(bg)):0.00}");
        }
    }
}
