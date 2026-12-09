using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.App.Controls;
using PersonalAssistant.VoiceChat.App.Properties;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Control;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>The « Réglages » window: one non-modal window over the main one, its pages, the options moved out of the
/// side bar with their descriptions, and the control point's routes to it. Real WPF windows, like
/// <see cref="ToolsWindowTests"/>.</summary>
public sealed class SettingsWindowTests
{
    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static IEnumerable<T> Logical<T>(DependencyObject root) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (var nested in Logical<T>(child)) yield return nested;
        }
    }

    private static T? Ancestor<T>(DependencyObject item) where T : DependencyObject
    {
        for (var d = LogicalTreeHelper.GetParent(item); d is not null; d = LogicalTreeHelper.GetParent(d))
            if (d is T match) return match;
        return null;
    }

    private static JsonElement Json(CallToolResult result) =>
        result.StructuredContent is { } content
            ? JsonSerializer.SerializeToElement(content)
            : JsonDocument.Parse(Assert.IsType<TextContentBlock>(result.Content[0]).Text).RootElement;

    [Fact]
    public Task Project_root_is_validated_shared_with_control_and_remembered() => WpfHost.RunAsync(async () =>
    {
        using var holder = new TestWindow();
        var first = Path.Combine(holder.Root, "first");
        var second = Path.Combine(holder.Root, "second");
        Directory.CreateDirectory(first);
        Directory.CreateDirectory(second);
        using (var t = new TestWindow(root: holder.Root))
        {
            var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
            try
            {
                main.Show();
                t.View.ShowSettingsPageCommand.Execute("answer");
                t.View.OpenSettingsWindowCommand.Execute(null);
                await Settle();
                var input = (TextBox)main.SettingsWin!.FindName("ProjectsRootInput");
                var save = (Button)main.SettingsWin.FindName("ProjectsRootSave");
                Assert.Equal("", input.Text);
                input.Text = first;
                save.Command.Execute(null);
                Assert.Equal(first, t.View.ProjectsRoot);
                input.Text = "relative";
                save.Command.Execute(null);
                Assert.Equal(first, t.View.ProjectsRoot);
                Assert.False(string.IsNullOrEmpty(t.View.ProjectsRootError));

                var adapter = new AssistantControlAdapter(t.View, Dispatcher.CurrentDispatcher, new ControlEventLog());
                await Assert.ThrowsAsync<ControlException>(() => adapter.SetOptionsAsync(new ControlOptions
                    { ProjectsRoot = Path.Combine(holder.Root, "missing"), Relay = false }, CancellationToken.None));
                Assert.Equal(first, (await adapter.GetStateAsync(CancellationToken.None)).ProjectsRoot);
                await adapter.SetOptionsAsync(new ControlOptions { ProjectsRoot = second }, CancellationToken.None);
                Assert.Equal(second, input.Text);
            }
            finally { main.Close(); }
        }
        using (var restarted = new TestWindow(root: holder.Root))
        {
            Assert.Equal(second, restarted.View.ProjectsRoot);
            restarted.View.ProjectsRootDraft = "";
            restarted.View.SaveProjectsRootCommand.Execute(null);
            Assert.Equal("", restarted.View.ProjectsRoot);
        }
        using var again = new TestWindow(root: holder.Root);
        Assert.Equal("", again.View.ProjectsRoot);
    });

    [Fact]
    public Task Reglages_opens_once_comes_to_the_front_and_leaves_the_side_bar_alone() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            await Settle();
            t.View.OpenSettingsWindowCommand.Execute(null); // the rail's icon and the menu item
            await Settle();
            var settings = main.SettingsWin!;
            Assert.True(settings.IsVisible);
            Assert.Same(main, settings.Owner);
            Assert.True(t.View.SettingsWindowOpen);
            t.View.ShowSideViewCommand.Execute("settings"); // the old route: the same window
            await Settle();
            Assert.Same(settings, main.SettingsWin);
            Assert.Single(Application.Current.Windows.OfType<SettingsWindow>(), w => w.Owner == main); // other test classes run windows at the same time
            Assert.Equal(MainViewModel.ConversationsView, t.View.MainSideView);
            Assert.Equal(MainViewModel.ListeningPage, t.View.SettingsPage);
        }
        finally { main.Close(); }
    });

    [Fact]
    public Task Reglages_goes_with_a_hidden_owner_and_closes_with_it() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            t.View.OpenSettingsWindowCommand.Execute(null);
            await Settle();
            var settings = main.SettingsWin!;
            main.Hide(); // « réduire dans la zone de notification »
            await Settle();
            Assert.False(settings.IsVisible);
            Assert.True(t.View.SettingsWindowOpen);
            main.Show();
            await Settle();
            Assert.True(settings.IsVisible);
            Assert.Same(settings, main.SettingsWin);
        }
        finally { main.Close(); }
        await Settle();
        Assert.False(t.View.SettingsWindowOpen); // quitting closed it
    });

    [Fact]
    public Task A_saved_settings_view_restores_the_conversations_and_opens_no_window() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow(sideView: "settings");
        Assert.Equal(MainViewModel.ConversationsView, t.View.MainSideView);
        Assert.False(t.View.SettingsWindowOpen);
        await Settle();
    });

    [Fact]
    public Task Every_option_of_the_old_view_is_in_a_page_with_its_description() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            t.View.OpenSettingsWindowCommand.Execute(null);
            await Settle();
            var settings = main.SettingsWin!;
            // The options Réglages had in the side bar, by page (checklist against the old XAML), then the new ones.
            var pages = new Dictionary<string, string[]>
            {
                ["ListeningPage"] = [Strings.Main_MainsLibresDetectionDeLa, Strings.Main_CommandesVocales, Strings.Main_ReconnaitreLesVoix,
                    Strings.Main_ProposerUnProfilAuxNouvelles, Strings.Main_TranscriptionWhisper],
                ["AnswerPage"] = [Strings.Main_Conversation, Strings.Main_CiterLaMemoire],
                ["WebPage"] = [Strings.Main_RechercheWeb, Strings.Main_RechercheAutomatique, Strings.Main_LireLesPagesWeb, Strings.Main_AfficherLaPageWeb,
                    Strings.Main_CarnetsNotebookLM],
                ["AppearancePage"] = [Strings.Main_ReduireDansLaZoneDe],
                ["UpdatesPage"] = [Strings.Main_VerifierLesMisesAJour],
            };
            foreach (var (page, labels) in pages)
            {
                var panel = (FrameworkElement)settings.FindName(page);
                var checks = Logical<CheckBox>(panel).ToList();
                Assert.Equal(labels, checks.Select(c => (string)c.Content));
                foreach (var check in checks)
                    Assert.False(string.IsNullOrWhiteSpace(Ancestor<SettingsOption>(check)?.Description), (string)check.Content);
            }
            foreach (var combo in new[] { "MicrophoneChoice", "ThemeChoice" })
                Assert.False(string.IsNullOrWhiteSpace(Ancestor<SettingsOption>((ComboBox)settings.FindName(combo))!.Description), combo);
            Assert.False(string.IsNullOrWhiteSpace(((SettingsOption)settings.FindName("NewVoiceModeOption")).Description));
            Assert.Same(t.View.CheckUpdatesCommand, Logical<Button>((FrameworkElement)settings.FindName("UpdatesPage")).Single().Command);

            // Nested as before: Recherche automatique and Lire les pages web under Recherche web, Afficher la page web under those.
            Assert.Equal(28, ((SettingsOption)settings.FindName("AutoSearchOption")).Margin.Left);
            Assert.Equal(28, ((SettingsOption)settings.FindName("BrowseOption")).Margin.Left);
            Assert.Equal(56, ((SettingsOption)settings.FindName("ShowWebViewOption")).Margin.Left);
        }
        finally { main.Close(); }
    });

    [Fact]
    public Task A_disabled_option_says_why_under_its_label_and_the_header_names_whose_settings() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            t.View.Mode = PersonalAssistant.VoiceChat.Core.Llm.PipelineMode.Answer;
            t.View.Relay = true;
            t.View.BrowserAvailable = false;
            t.View.ShowSettingsPageCommand.Execute("web");
            t.View.OpenSettingsWindowCommand.Execute(null);
            await Settle();
            var settings = main.SettingsWin!;
            Assert.True(((FrameworkElement)settings.FindName("WebPage")).IsVisible);
            var browse = (SettingsOption)settings.FindName("BrowseOption");
            Assert.False(browse.IsEnabled);
            var reason = (TextBlock)browse.Template.FindName("Reason", browse);
            var description = (TextBlock)browse.Template.FindName("Description", browse);
            Assert.True(reason.IsVisible);
            Assert.False(description.IsVisible);
            Assert.Equal(t.View.BrowseDisabledReason, reason.Text);
            Assert.False(string.IsNullOrWhiteSpace(reason.Text));

            t.View.BrowserAvailable = true;
            await Settle();
            Assert.False(reason.IsVisible);
            Assert.True(description.IsVisible);
            Assert.Equal(Strings.Settings_Browse_Desc, description.Text);

            Assert.Equal(t.View.SettingsOwnerLabel, ((TextBlock)settings.FindName("SettingsOwner")).Text);
        }
        finally { main.Close(); }
    });

    [Fact]
    public Task An_agent_opens_a_page_and_closing_twice_reports_one_close() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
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
            async Task<JsonElement> Set(string name, object? value) =>
                Json(await client.CallToolAsync("set_options", new Dictionary<string, object?> { [name] = value }));
            async Task<List<JsonElement>> Events(string type) =>
                [.. Json(await client.CallToolAsync("get_events", new Dictionary<string, object?> { ["after_seq"] = 0 }))
                    .GetProperty("events").EnumerateArray().Where(e => e.GetProperty("type").GetString() == type)];

            var state = await Set("settings_page", "web");
            Assert.True(state.GetProperty("settingsWindowOpen").GetBoolean());
            Assert.Equal("web", state.GetProperty("settingsPage").GetString());
            Assert.True(main.SettingsWin!.IsVisible);
            Assert.Single(await Events("settings_window_opened"));
            Assert.Equal("web", (await Events("settings_page_changed")).Single().GetProperty("data").GetProperty("page").GetString());

            await Set("settings_page", "web"); // already there: nothing new
            await Set("settings_window", true);
            Assert.Single(await Events("settings_window_opened"));
            Assert.Single(await Events("settings_page_changed"));

            state = await Set("side_view", "settings"); // the old value: the window, the side bar untouched
            Assert.True(state.GetProperty("settingsWindowOpen").GetBoolean());
            Assert.Equal("conversations", state.GetProperty("mainSideView").GetString());

            state = await Set("settings_window", false);
            Assert.False(state.GetProperty("settingsWindowOpen").GetBoolean());
            await Settle();
            Assert.Null(main.SettingsWin);
            await Set("settings_window", false);
            Assert.Single(await Events("settings_window_closed"));
            Assert.Equal("web", t.View.SettingsPage); // kept for next time
        }
        finally { main.Close(); }
    });
}
