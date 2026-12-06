using PersonalAssistant.VoiceChat.Core.Updates;

namespace PersonalAssistant.VoiceChat.Core.Tests;

public sealed class ChangelogTests
{
    private const string Sample = """
        # Nouveautés

        Une introduction, avec `## 9.9.9 — dans des guillemets` qui n'est pas une section.

        ## 0.2.0 — 2026-12-06

        - Thème clair.
        - Une ligne longue
          qui continue ici.
        * Une étoile compte aussi.

        ## 0.1.51 - 2026-12-05

        - Une correction.

        ## 0.1.50
        - Sans date.
        """;

    [Fact]
    public void Parses_every_version_section_newest_first_with_its_date_and_lines()
    {
        var sections = ChangelogReader.Parse(Sample);
        Assert.Equal(["0.2.0", "0.1.51", "0.1.50"], sections.Select(s => s.Version));
        Assert.Equal("2026-12-06", sections[0].Date);
        Assert.Equal("2026-12-05", sections[1].Date);
        Assert.Equal("", sections[2].Date);
        Assert.Equal(["Thème clair.", "Une ligne longue qui continue ici.", "Une étoile compte aussi."], sections[0].Lines);
        Assert.Equal(["Sans date."], sections[2].Lines);
    }

    [Fact]
    public void Finds_the_section_of_a_version_compared_on_x_y_z()
    {
        Assert.Equal(["Une correction."], ChangelogReader.Section(Sample, "0.1.51")!.Lines);
        Assert.Equal("0.2.0", ChangelogReader.Section(Sample, "0.2")!.Version);
        Assert.Equal("0.2.0", ChangelogReader.Section(Sample, "0.2.0+4c5a8e1")!.Version);
    }

    [Fact]
    public void A_missing_version_or_file_gives_no_section()
    {
        Assert.Null(ChangelogReader.Section(Sample, "0.3.0"));
        Assert.Null(ChangelogReader.Section(Sample, "pas une version"));
        Assert.Null(ChangelogReader.Section(null, "0.2.0"));
        Assert.Empty(ChangelogReader.Parse(""));
        Assert.Null(ChangelogReader.ReadFile(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "CHANGELOG.md")));
    }

    [Fact]
    public void Malformed_lines_are_skipped_without_hiding_the_rest()
    {
        const string text = """
            ## Unreleased
            - Pas encore publié.
            ## 0.2.0beta
            - Une préversion mal écrite.
            ## 0.2.0 (brouillon)
            - Un titre qui n'est pas une version suivie d'une date.
            ## 0.1.9 — 2026-11-01
            Une ligne sans tiret, ignorée.
            -
            -
            - Le bon point.
            ##0.1.8
            - Collé au titre.
            ## 0.1.7 — 2026-10-01
            - Le suivant se lit encore.
            """;
        var sections = ChangelogReader.Parse(text);
        Assert.Equal(["0.1.9", "0.1.7"], sections.Select(s => s.Version));
        Assert.Equal(["Le bon point."], sections[0].Lines);
        Assert.Equal(["Le suivant se lit encore."], sections[1].Lines);
    }

    [Fact]
    public void The_repository_changelog_starts_with_the_version_being_built()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PersonalAssistantVoiceChat.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var props = System.Xml.Linq.XDocument.Load(Path.Combine(dir!.FullName, "Directory.Build.props"));
        var version = props.Descendants("Version").First().Value;
        var sections = ChangelogReader.Parse(File.ReadAllText(Path.Combine(dir.FullName, ChangelogReader.FileName)));
        Assert.Equal(version, sections[0].Version);
        Assert.All(sections, s => Assert.NotEmpty(s.Lines));
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", sections[0].Date);
    }

    [Theory]
    [InlineData("0.2.0", "0.1.51", true, true)]   // an update
    [InlineData("0.2.0", null, true, true)]       // an update from a version that did not remember it
    [InlineData("0.2.0", null, false, false)]     // the very first start: « Mise en route » instead
    [InlineData("0.2.0", "0.1.51", false, false)] // set up never finished: still « Mise en route »
    [InlineData("0.2.0", "0.2.0", true, false)]   // already seen
    [InlineData("0.2.0", "0.3.0", true, false)]   // going back to an older version
    [InlineData("0.2.0+abc", "0.2", true, false)]
    [InlineData("pas une version", "0.1.0", true, false)]
    public void Nouveautes_show_once_per_newer_version_and_never_on_the_first_start(string running, string? lastSeen, bool setupDone, bool shows) =>
        Assert.Equal(shows, WhatsNew.ShouldShow(running, lastSeen, setupDone));
}

public sealed class ThirdPartyNoticesTests
{
    [Fact]
    public void Reads_the_component_rows_and_skips_the_header_the_separator_and_odd_rows()
    {
        const string text = """
            # Third-party notices

            | Component | Version | Licence | Project |
            | --- | --- | --- | --- |
            | NAudio (Core, Wasapi) | 3.3.0 | MIT | https://github.com/naudio/NAudio |
            | Une ligne | à trois | cellules |
            | MakeHuman assets (`assets/face/CREDITS.md`) | — | CC0-1.0 | https://www.makehumancommunity.org |
            Du texte | qui n'est pas | une ligne | de tableau
            """;
        var components = ThirdPartyNotices.Parse(text);
        Assert.Equal(2, components.Count);
        Assert.Equal(new ThirdPartyComponent("NAudio (Core, Wasapi)", "3.3.0", "MIT", "https://github.com/naudio/NAudio"), components[0]);
        Assert.Equal("MakeHuman assets (assets/face/CREDITS.md)", components[1].Name);
        Assert.Empty(ThirdPartyNotices.Parse(null));
    }

    [Fact]
    public void The_repository_notices_list_every_package_the_app_references()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PersonalAssistantVoiceChat.sln"))) dir = dir.Parent;
        var components = ThirdPartyNotices.Parse(File.ReadAllText(Path.Combine(dir!.FullName, ThirdPartyNotices.FileName)));
        Assert.All(components, c => Assert.StartsWith("https://", c.Url));
        var packages = Directory.GetFiles(Path.Combine(dir.FullName, "src"), "*.csproj", SearchOption.AllDirectories)
            .SelectMany(p => System.Xml.Linq.XDocument.Load(p).Descendants("PackageReference"))
            .Select(r => (Name: (string)r.Attribute("Include")!, Version: (string)r.Attribute("Version")!))
            .Where(r => !r.Name.EndsWith(".AspNetCore", StringComparison.Ordinal) && !r.Name.StartsWith("NAudio", StringComparison.Ordinal))
            .Distinct();
        foreach (var (name, version) in packages)
        {
            var key = name == "org.k2fsa.sherpa.onnx" ? "sherpa-onnx" : name;
            Assert.Contains(components, c => c.Name.StartsWith(key, StringComparison.Ordinal) && c.Version == version);
        }
        Assert.Contains(components, c => c.Name.StartsWith("NAudio", StringComparison.Ordinal));
    }
}
