using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>The window's text comes from Properties/Strings.resx, in French (ui-text, « Text kept in resources »).</summary>
public sealed partial class UiTextTests
{
    private const string TextProperties = @"Content|Text|ToolTip|Header|Title|AutomationProperties\.Name|AutomationProperties\.HelpText";

    [GeneratedRegex(@"(?<=\s)(?<prop>" + TextProperties + @")=""(?<value>[^""]*)""")]
    private static partial Regex TextAttribute();

    [GeneratedRegex(@"<Setter Property=""(?<prop>" + TextProperties + @")"" Value=""(?<value>[^""]*)""")]
    private static partial Regex TextSetter();

    private static string ResxPath => Path.Combine(RepoFiles.AppDirectory, "Properties", "Strings.resx");

    private static Dictionary<string, string> Resx() =>
        XDocument.Load(ResxPath).Root!.Elements("data").ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    /// <summary>A literal is allowed when it has no letter: an icon glyph, a symbol or punctuation.</summary>
    internal static IEnumerable<string> Literals(string fileName, string xaml) =>
        TextAttribute().Matches(xaml).Concat(TextSetter().Matches(xaml))
            .Select(m => (Prop: m.Groups["prop"].Value, Value: WebUtility.HtmlDecode(m.Groups["value"].Value)))
            .Where(x => !x.Value.StartsWith('{') && x.Value.Any(char.IsLetter))
            .Select(x => $"{fileName}: {x.Prop}=« {x.Value} »");

    [Fact]
    public void Views_set_no_literal_text_on_a_visible_text_property()
    {
        var found = RepoFiles.ViewXaml().SelectMany(f => Literals(Path.GetFileName(f), File.ReadAllText(f))).ToList();
        Assert.True(found.Count == 0, "Literal texts in views (add them to Properties/Strings.resx and use {x:Static p:Strings.Key}): "
                                      + string.Join(", ", found));
    }

    [Fact]
    public void The_check_names_the_view_and_the_text_of_a_literal_label()
    {
        var found = Literals("MainWindow.xaml", """<Button Content="Envoyer" Command="{Binding SendCommand}" />""").ToList();
        Assert.Equal(["MainWindow.xaml: Content=« Envoyer »"], found);
        Assert.Empty(Literals("MainWindow.xaml", """<TextBlock Text="&#xE710;" /><TextBlock Text=" — " /><Button Content="{x:Static p:Strings.Main_Envoyer}" />"""));
    }

    [Fact]
    public void Every_resource_a_view_uses_exists()
    {
        var keys = Resx().Keys.ToHashSet();
        var missing = RepoFiles.ViewXaml()
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\{x:Static p:Strings\.(\w+)\}").Select(m => (File: Path.GetFileName(f), Key: m.Groups[1].Value)))
            .Where(x => !keys.Contains(x.Key)).Select(x => $"{x.File}: {x.Key}").Distinct().ToList();
        Assert.True(missing.Count == 0, "Keys missing from Strings.resx: " + string.Join(", ", missing));
    }

    [Fact]
    public void The_generated_accessor_matches_the_resx()
    {
        var generated = typeof(Strings).GetProperties().Where(p => p.PropertyType == typeof(string)).Select(p => p.Name).ToHashSet();
        var resx = Resx();
        Assert.True(generated.SetEquals(resx.Keys),
            "Strings.Designer.cs is out of date (run python tools/strings/gen_designer.py). Only in resx: "
            + string.Join(", ", resx.Keys.Except(generated)) + ". Only in Designer: " + string.Join(", ", generated.Except(resx.Keys)));
        foreach (var (key, value) in resx) Assert.Equal(value, Strings.ResourceManager.GetString(key));
    }

    [Fact]
    public void Format_strings_have_consecutive_placeholders()
    {
        var bad = Resx().Where(kv =>
        {
            var used = Regex.Matches(kv.Value, @"(?<!\{)\{(\d+)(?::[^}]*)?\}(?!\})").Select(m => int.Parse(m.Groups[1].Value)).Distinct().Order().ToList();
            return used.Count > 0 && !used.SequenceEqual(Enumerable.Range(0, used.Count));
        }).Select(kv => kv.Key).ToList();
        Assert.True(bad.Count == 0, "Placeholders skipped a number: " + string.Join(", ", bad));
    }

    [Fact]
    public void The_processing_status_reads_in_french() =>
        Assert.Equal("Transcription en cours…", Strings.Main_StatusTranscribing);
}
