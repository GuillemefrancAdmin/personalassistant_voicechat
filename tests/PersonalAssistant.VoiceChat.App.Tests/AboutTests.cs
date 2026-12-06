using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>« Nouveautés » after an update (once, never on the first start) and Outils › « À propos ». Real windows on
/// temporary folders, with a CHANGELOG.md and THIRD-PARTY-NOTICES.md written next to the « exe ».</summary>
public sealed class AboutTests
{
    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static JsonElement Json(CallToolResult result) =>
        result.StructuredContent is { } content
            ? JsonSerializer.SerializeToElement(content)
            : JsonDocument.Parse(Assert.IsType<TextContentBlock>(result.Content[0]).Text).RootElement;

    /// <summary>A computer's folder: the docs next to the « exe », and preferences that remember <paramref name="lastSeen"/>
    /// (none at all for a first start).</summary>
    internal static string Computer(string? lastSeen, bool firstStart = false)
    {
        var root = Path.Combine(Path.GetTempPath(), "pa-vc-about-" + Guid.NewGuid().ToString("N"));
        WriteDocs(Path.Combine(root, "app"));
        if (!firstStart)
            File.WriteAllText(Path.Combine(root, "preferences.json"), lastSeen is null
                ? """{ "voiceDisplay": "waveform", "face": false }"""
                : $$"""{ "voiceDisplay": "waveform", "face": false, "lastSeenVersion": "{{lastSeen}}" }""");
        return root;
    }

    internal static void WriteDocs(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "CHANGELOG.md"), $"""
            # Nouveautés

            ## {MainViewModel.AppVersion} — 2026-12-06

            - Thème clair.
            - Une fenêtre Réglages.

            ## 0.0.1 — 2026-01-01

            - La première version.
            """);
        File.WriteAllText(Path.Combine(directory, "THIRD-PARTY-NOTICES.md"), """
            | Component | Version | Licence | Project |
            | --- | --- | --- | --- |
            | NAudio (Core, Wasapi) | 3.3.0 | MIT | https://github.com/naudio/NAudio |
            | Vosk | 0.3.38 | Apache-2.0 | https://github.com/alphacep/vosk-api |
            """);
        File.WriteAllText(Path.Combine(directory, "LICENSE"), "Apache License, Version 2.0");
    }

    [Fact]
    public Task After_an_update_Nouveautes_shows_the_version_lines_once() => WpfHost.RunAsync(async () =>
    {
        var root = Computer(lastSeen: "0.0.1");
        try
        {
            using (var first = new TestWindow(root: root))
            {
                var events = new List<string>();
                first.View.Activity += (type, _) => events.Add(type);
                Assert.True(first.View.ShowWhatsNew);
                Assert.Equal(MainViewModel.AppVersion, first.View.WhatsNewVersion);
                Assert.Equal(["Thème clair.", "Une fenêtre Réglages."], first.View.WhatsNewLines);
                Assert.Equal($"Nouveautés de la version {MainViewModel.AppVersion}", first.View.WhatsNewTitle);

                var main = new MainWindow { DataContext = first.View, Width = 1200, Height = 800 };
                try
                {
                    main.Show();
                    await Settle();
                    Assert.Contains("whats_new_shown", events);
                    var banner = (FrameworkElement)main.FindName("WhatsNewBanner");
                    Assert.True(banner.IsVisible);
                    first.View.DismissWhatsNewCommand.Execute(null); // « Fermer »
                    await Settle();
                    Assert.False(banner.IsVisible);
                    Assert.False(first.View.ShowWhatsNew);
                }
                finally { main.Close(); }
            } // closing saves the preferences
            Assert.Equal(MainViewModel.AppVersion, UserPreferences.Load(Path.Combine(root, "preferences.json")).LastSeenVersion);
            using var second = new TestWindow(root: root);
            Assert.False(second.View.ShowWhatsNew); // once per version
        }
        finally { Directory.Delete(root, true); }
    });

    [Fact]
    public Task An_update_from_a_version_that_did_not_remember_it_shows_Nouveautes() => WpfHost.RunAsync(() =>
    {
        var root = Computer(lastSeen: null);
        try
        {
            using var t = new TestWindow(root: root);
            Assert.True(t.View.ShowWhatsNew);
        }
        finally { Directory.Delete(root, true); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_first_start_shows_Mise_en_route_not_Nouveautes_and_remembers_the_version() => WpfHost.RunAsync(() =>
    {
        var root = Computer(lastSeen: null, firstStart: true);
        try
        {
            using (var t = new TestWindow(root: root, firstStart: true))
            {
                Assert.False(t.View.ShowWhatsNew);
                Assert.False(t.View.SetupDone);
            }
            Assert.Equal(MainViewModel.AppVersion, UserPreferences.Load(Path.Combine(root, "preferences.json")).LastSeenVersion);
        }
        finally { Directory.Delete(root, true); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_version_without_a_changelog_section_shows_no_banner() => WpfHost.RunAsync(() =>
    {
        var root = Computer(lastSeen: "0.0.1");
        File.WriteAllText(Path.Combine(root, "app", "CHANGELOG.md"), "## 0.0.1 — 2026-01-01\n- La première version.\n");
        try
        {
            using var t = new TestWindow(root: root);
            Assert.False(t.View.ShowWhatsNew);
        }
        finally { Directory.Delete(root, true); }
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_propos_shows_the_version_licence_components_and_changelog_and_opens_links() => WpfHost.RunAsync(async () =>
    {
        var root = Computer(lastSeen: "0.0.1");
        try
        {
            using var t = new TestWindow(root: root);
            var opened = new List<string>();
            t.View.OpenUri = opened.Add;
            var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
            try
            {
                main.Show();
                await Settle();
                t.View.ShowWhatsNewInAboutCommand.Execute(null); // « Tout voir dans À propos »
                await Settle();
                Assert.False(t.View.ShowWhatsNew);
                Assert.True(t.View.ToolsWindowOpen);
                Assert.Equal(MainViewModel.AboutView, t.View.ToolsView);
                Assert.True(((FrameworkElement)main.Tools!.FindName("AboutPage")).IsVisible);
                Assert.Contains(MainViewModel.AppVersion, t.View.AboutVersionText);
                Assert.Equal(["NAudio (Core, Wasapi)", "Vosk"], t.View.AboutComponents.Select(c => c.Name));
                Assert.Equal("NAudio (Core, Wasapi) 3.3.0, licence MIT", t.View.AboutComponents[0].ToString());
                Assert.Equal([$"{MainViewModel.AppVersion} — 2026-12-06", "0.0.1 — 2026-01-01"], t.View.AboutChangelog.Select(v => v.Title));
                Assert.False(t.View.HasAboutMissing);

                t.View.OpenRepositoryCommand.Execute(null);
                t.View.OpenComponentCommand.Execute(t.View.AboutComponents[1]);
                t.View.OpenLicenceCommand.Execute(null);
                Assert.Equal(["https://github.com/" + AppSettings.DefaultUpdateRepo, "https://github.com/alphacep/vosk-api",
                    Path.Combine(root, "app", "LICENSE")], opened);
            }
            finally { main.Close(); }
        }
        finally { Directory.Delete(root, true); }
    });

    [Fact]
    public Task A_propos_says_which_file_is_missing() => WpfHost.RunAsync(() =>
    {
        using var t = new TestWindow(); // no docs next to the « exe »
        t.View.OpenTool(MainViewModel.AboutView);
        Assert.True(t.View.HasAboutMissing);
        Assert.Contains("CHANGELOG.md", t.View.AboutMissing);
        Assert.Empty(t.View.AboutChangelog);
        return Task.CompletedTask;
    });

    [Fact]
    public Task An_agent_opens_A_propos_and_reads_the_Nouveautes_banner() => WpfHost.RunAsync(async () =>
    {
        var root = Computer(lastSeen: "0.0.1");
        try
        {
            using var t = new TestWindow(root: root);
            var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
            try
            {
                main.Show();
                await Settle();
                var log = new ControlEventLog();
                var adapter = new AssistantControlAdapter(t.View, Dispatcher.CurrentDispatcher, log);
                await using var server = await ControlServer.StartAsync(0, "test-token", adapter, log);
                await using var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
                {
                    Endpoint = server.Endpoint,
                    TransportMode = HttpTransportMode.StreamableHttp,
                    AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer test-token" },
                }));
                var state = Json(await client.CallToolAsync("get_state"));
                Assert.Equal(MainViewModel.AppVersion, state.GetProperty("whatsNew").GetProperty("version").GetString());
                Assert.Equal(2, state.GetProperty("whatsNew").GetProperty("lines").GetArrayLength());

                var mainView = t.View.MainSideView;
                state = Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { ["side_view"] = "about" }));
                Assert.Equal("about", state.GetProperty("toolsView").GetString());
                Assert.True(state.GetProperty("toolsWindowOpen").GetBoolean());
                Assert.Equal(mainView, state.GetProperty("mainSideView").GetString());
                Assert.True(((FrameworkElement)main.Tools!.FindName("AboutPage")).IsVisible);
                Assert.NotEmpty(t.View.AboutComponents);

                t.View.DismissWhatsNewCommand.Execute(null);
                state = Json(await client.CallToolAsync("get_state"));
                Assert.False(state.TryGetProperty("whatsNew", out var none) && none.ValueKind != JsonValueKind.Null);
            }
            finally
            {
                main.Tools?.Close();
                main.Close();
            }
        }
        finally { Directory.Delete(root, true); }
    });
}
