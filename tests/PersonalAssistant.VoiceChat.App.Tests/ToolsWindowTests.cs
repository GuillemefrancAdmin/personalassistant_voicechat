using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Control;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>The « Outils » window: one non-modal window over the main one, its menu, the shared state behind it and the
/// control point's routes to it. Real WPF windows on temporary folders, like <see cref="UpdateCommandTests"/>.</summary>
public sealed class ToolsWindowTests
{
    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();

    private static Button MenuItem(Window tools, string name) =>
        FindAll<Button>(tools).First(b => AutomationProperties.GetName(b) == name);

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in FindAll<T>(child)) yield return nested;
        }
    }

    private static JsonElement Json(CallToolResult result) =>
        result.StructuredContent is { } content
            ? JsonSerializer.SerializeToElement(content)
            : JsonDocument.Parse(Assert.IsType<TextContentBlock>(result.Content[0]).Text).RootElement;

    // ---- Selection and what is remembered ----

    [Fact]
    public Task A_saved_tool_is_the_last_tool_and_opens_no_window() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow(sideView: "journal");
        Assert.Equal(MainViewModel.LogView, t.View.ToolsView);
        Assert.Equal(MainViewModel.ConversationsView, t.View.MainSideView);
        Assert.Equal(MainViewModel.LogView, t.View.SideView);
        Assert.False(t.View.ToolsWindowOpen);
        await Settle();
    });

    [Fact]
    public Task A_saved_main_view_is_restored_and_the_default_tool_is_Serveur() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow(sideView: "voices");
        Assert.Equal(MainViewModel.VoicesView, t.View.MainSideView);
        Assert.Equal(MainViewModel.ServerView, t.View.ToolsView);
        Assert.Equal(MainViewModel.VoicesView, t.View.SideView);
        await Settle();
    });

    [Fact]
    public Task The_last_choice_is_saved_under_the_old_name_and_each_surface_keeps_its_own_view() => WpfHost.RunAsync(async () =>
    {
        string saved;
        using (var t = new TestWindow())
        {
            t.View.ShowSideViewCommand.Execute("voices");
            t.View.ShowToolCommand.Execute("diagnostics");
            Assert.Equal(MainViewModel.VoicesView, t.View.MainSideView); // selecting a tool leaves the side bar alone
            Assert.Equal(MainViewModel.DiagnosticsView, t.View.ToolsView);
            Assert.Equal(MainViewModel.DiagnosticsView, t.View.SideView);
            t.View.ShowSideViewCommand.Execute("assistant");
            Assert.Equal(MainViewModel.DiagnosticsView, t.View.ToolsView); // and the side bar leaves the tool alone
            Assert.Equal(MainViewModel.AssistantView, t.View.SideView);
            t.View.ShowToolCommand.Execute("journal");
            t.View.Dispose(); // writes what is waiting
            saved = File.ReadAllText(t.PreferencesPath);
        }
        Assert.Contains("\"sideView\": \"journal\"", saved.Replace("\"sideView\":\"journal\"", "\"sideView\": \"journal\""));
        await Settle();
    });

    [Fact]
    public Task A_legacy_side_view_command_for_a_tool_goes_to_Outils() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        t.View.ShowSideViewCommand.Execute("journal");
        Assert.Equal(MainViewModel.LogView, t.View.ToolsView);
        Assert.Equal(MainViewModel.ConversationsView, t.View.MainSideView);
        await Settle();
    });

    // ---- The window ----

    [Fact]
    public Task The_wrench_opens_one_window_centered_over_the_main_one_and_a_second_click_activates_it() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800, Left = 100, Top = 60 };
        try
        {
            main.Show();
            await Settle();
            var events = new List<string>();
            t.View.Activity += (type, _) => events.Add(type);
            Assert.False(t.View.ToolsWindowOpen);

            Invoke(FindAll<Button>(main).First(b => b.Name == "ToolsButton"));
            await Settle();
            var tools = main.Tools;
            Assert.NotNull(tools);
            Assert.True(tools!.IsVisible);
            Assert.True(t.View.ToolsWindowOpen);
            Assert.Same(main, tools.Owner);
            Assert.True(main.IsEnabled); // not modal
            Assert.Equal(main.Left + main.Width / 2, tools.Left + tools.Width / 2, 2);
            Assert.Equal(main.Top + main.Height / 2, tools.Top + tools.Height / 2, 2);
            Assert.Equal(1, events.Count(e => e == "tools_window_opened"));

            t.View.OpenToolsWindowCommand.Execute(null);
            await Settle();
            Assert.Same(tools, main.Tools);
            Assert.Equal(1, events.Count(e => e == "tools_window_opened")); // activated, not opened again
            Assert.Single(Application.Current.Windows.OfType<ToolsWindow>(), w => w.Owner == main); // other test classes run windows at the same time

            tools.Close();
            await Settle();
            Assert.True(main.IsVisible);
            Assert.False(t.View.ToolsWindowOpen);
            Assert.Null(main.Tools);
            Assert.Equal(1, events.Count(e => e == "tools_window_closed"));
        }
        finally { main.Close(); }
    });

    [Fact]
    public Task The_menu_switches_tools_with_the_keyboard_available_and_keeps_the_main_sidebar() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            t.View.ShowSideViewCommand.Execute("voices");
            t.View.OpenToolsWindowCommand.Execute(null);
            await Settle();
            var tools = main.Tools!;
            foreach (var name in new[] { "Serveur", "Vérifications", "Journal", "Vérifier les mises à jour", "Redémarrer l'application" })
            {
                var item = MenuItem(tools, name);
                Assert.True(item.IsVisible && item.Focusable && KeyboardNavigation.GetIsTabStop(item), name);
            }
            Invoke(MenuItem(tools, "Journal"));
            await Settle();
            Assert.Equal(MainViewModel.LogView, t.View.ToolsView);
            Invoke(MenuItem(tools, "Vérifications"));
            await Settle();
            Assert.Equal(MainViewModel.DiagnosticsView, t.View.ToolsView);
            Assert.Equal(MainViewModel.VoicesView, t.View.MainSideView);
            Assert.Same(t.View.RestartFreshCommand, MenuItem(tools, "Redémarrer l'application").Command);
            Assert.Same(t.View.CheckUpdatesCommand, MenuItem(tools, "Vérifier les mises à jour").Command);
        }
        finally { main.Close(); }
    });

    [Fact]
    public Task Outils_goes_with_a_hidden_owner_and_comes_back_with_it() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            t.View.OpenToolsWindowCommand.Execute(null);
            await Settle();
            var tools = main.Tools!;
            main.Hide(); // « réduire dans la zone de notification »
            await Settle();
            Assert.False(tools.IsVisible);
            Assert.True(t.View.ToolsWindowOpen); // still the same window, only out of sight
            main.Show();
            await Settle();
            Assert.True(tools.IsVisible);
            Assert.Same(tools, main.Tools);
        }
        finally { main.Close(); }
        await Settle();
        Assert.False(t.View.ToolsWindowOpen); // closing the owner closed its window
    });

    [Fact]
    public Task Pending_server_edits_and_check_results_survive_switching_closing_and_reopening() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            t.View.ShowSideViewCommand.Execute("voices");
            t.View.ShowToolCommand.Execute("server");
            t.View.OpenToolsWindowCommand.Execute(null);
            await Settle();
            var setting = t.View.ServerSettings.First(s => s.Kind == PersonalAssistant.VoiceChat.Core.Configuration.SettingKind.Text);
            var saved = setting.Saved;
            setting.Value = saved + "-edited";
            Assert.True(t.View.HasServerEdits);

            t.View.ShowToolCommand.Execute("journal");
            main.Tools!.Close();
            await Settle();
            t.View.ShowToolCommand.Execute("server"); // reselecting must not reload the editor
            t.View.OpenToolsWindowCommand.Execute(null);
            await Settle();

            Assert.True(t.View.HasServerEdits);
            Assert.Equal(saved + "-edited", t.View.ServerSettings.First(s => s.Key == setting.Key).Value);
            Assert.Equal(saved, t.View.ServerSettings.First(s => s.Key == setting.Key).Saved); // not saved until « Enregistrer »
            Assert.Equal(MainViewModel.VoicesView, t.View.MainSideView);
            t.View.CancelServerEditsCommand.Execute(null);
            Assert.False(t.View.HasServerEdits);
        }
        finally { main.Close(); }
    });

    // ---- The control point ----

    [Fact]
    public Task An_agent_opens_selects_and_closes_Outils_through_the_same_path_as_the_window() => WpfHost.RunAsync(async () =>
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

            var state = await Set("side_view", "voices");
            Assert.Equal("voices", state.GetProperty("mainSideView").GetString());
            Assert.False(state.GetProperty("toolsWindowOpen").GetBoolean());

            state = await Set("side_view", "journal"); // a legacy tool value opens Outils on that tool
            Assert.True(state.GetProperty("toolsWindowOpen").GetBoolean());
            Assert.Equal("journal", state.GetProperty("toolsView").GetString());
            Assert.Equal("journal", state.GetProperty("sideView").GetString());
            Assert.Equal("voices", state.GetProperty("mainSideView").GetString());
            Assert.True(main.Tools!.IsVisible);
            Assert.Single(await Events("tools_window_opened"));
            Assert.Single(await Events("tools_view_changed"));

            state = await Set("side_view", "assistant"); // the side bar navigates on its own
            Assert.Equal("assistant", state.GetProperty("mainSideView").GetString());
            Assert.Equal("journal", state.GetProperty("toolsView").GetString());
            Assert.True(state.GetProperty("toolsWindowOpen").GetBoolean());

            await Set("tools_window", true); // already open: nothing new
            await Set("side_view", "journal"); // already selected: nothing new
            Assert.Single(await Events("tools_window_opened"));
            Assert.Single(await Events("tools_view_changed"));

            state = await Set("tools_window", false);
            Assert.False(state.GetProperty("toolsWindowOpen").GetBoolean());
            Assert.Equal("journal", state.GetProperty("toolsView").GetString()); // the last tool is kept
            await Settle();
            Assert.Null(main.Tools);
            await Set("tools_window", false);
            Assert.Single(await Events("tools_window_closed"));

            var viewEvent = (await Events("tools_view_changed")).Single();
            Assert.DoesNotContain("value", viewEvent.GetRawText(), StringComparison.OrdinalIgnoreCase); // navigation only

            await Set("tools_window", true);
            state = await Set("side_view", "server");
            Assert.Equal("server", state.GetProperty("toolsView").GetString());
            Assert.Equal("assistant", state.GetProperty("mainSideView").GetString());
            Assert.Equal(2, (await Events("tools_view_changed")).Count);
        }
        finally { main.Close(); }
    });
}
