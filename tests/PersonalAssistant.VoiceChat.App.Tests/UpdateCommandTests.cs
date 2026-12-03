using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Updates;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>What the window's three update commands do: « Vérifier maintenant », « Plus tard » and « Mettre à jour ».
/// A real <see cref="MainViewModel"/> is built on temporary folders with a fake releases' source and an HTTP client
/// that answers 503 without the internet: no GitHub call, no browser, no model, no installer is ever started.</summary>
public sealed class UpdateCommandTests
{
    // Versions newer than the one the tests run in, so a published release always reads as an update.
    private static readonly Version Running = ReleaseVersion.FromAppVersion(MainViewModel.AppVersion) ?? new Version(0, 0, 0);
    private static readonly string Tag = $"v{Running.Major + 5}.1.2";
    private static readonly string VersionText = $"{Running.Major + 5}.1.2";
    private static readonly string NewerTag = $"v{Running.Major + 6}.1.2";
    private static readonly string NewerVersionText = $"{Running.Major + 6}.1.2";

    [Fact]
    public void InstallUpdate_refuses_when_no_version_is_ready()
    {
        using var window = new TestWindow(withReleases: false);
        Assert.False(window.View.UpdatesAvailable);

        window.View.InstallUpdateCommand.Execute(null);

        Assert.Equal(MainViewModel.NoUpdateReadyText, window.View.UpdateError);
        Assert.True(window.View.HasUpdateError);
        Assert.False(window.View.UpdateInstalling);
        Assert.False(window.View.ShowUpdateBanner);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task InstallUpdate_refuses_when_the_ready_installer_is_no_longer_there()
    {
        using var window = new TestWindow(withReleases: true);
        window.Releases.Publish(Tag);
        await window.View.CheckUpdatesAsync();
        Assert.Equal(VersionText, window.View.UpdateReadyVersion);
        Assert.StartsWith(window.Updates, window.Releases.DownloadedTo); // never the user's application data

        File.Delete(window.Releases.DownloadedTo!); // the installer was cleaned up after the check

        Assert.Equal(MainViewModel.NoUpdateReadyText, window.View.BeginInstallUpdate());
        Assert.False(window.View.UpdateInstalling);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task CheckUpdates_checks_once_and_reports_the_ready_version()
    {
        using var window = new TestWindow(withReleases: true);
        window.Releases.Publish(Tag);
        window.View.AutoUpdate = false;

        await window.View.CheckUpdatesCommand.ExecuteAsync(null);

        Assert.Equal(1, window.Releases.Checks);
        Assert.Equal(1, window.Releases.Downloads); // the installer came from the fake source, into the test's own folder
        Assert.Equal(VersionText, window.View.UpdateReadyVersion);
        Assert.Equal(UpdateChecker.ReadyText(VersionText), window.View.UpdateStatus);
        Assert.False(window.View.AutoUpdate);
        Assert.True(window.View.ShowUpdateBanner);
        Assert.False(window.View.UpdateInstalling);
        Assert.NotNull(window.View.UpdateLastCheck);
        Assert.False(window.View.CheckingUpdates);
        Assert.Contains(VersionText, window.View.UpdateSummary);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task CheckUpdates_says_checks_are_off_without_a_token()
    {
        using var window = new TestWindow(withReleases: false);

        var result = await window.View.CheckUpdatesAsync();

        Assert.Equal(UpdateCheckKind.NotConfigured, result.Kind);
        Assert.Equal(UpdateChecker.MissingTokenText, window.View.UpdateStatus);
        Assert.Equal(UpdateChecker.MissingTokenText, window.View.AutoUpdateTooltip);
        Assert.False(window.View.CheckingUpdates);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task DismissUpdate_hides_the_banner_until_a_newer_version_is_ready()
    {
        using var window = new TestWindow(withReleases: true);
        window.Releases.Publish(Tag);
        await window.View.CheckUpdatesAsync();
        Assert.True(window.View.ShowUpdateBanner);

        window.View.DismissUpdateCommand.Execute(null);

        Assert.False(window.View.ShowUpdateBanner);
        Assert.Equal(VersionText, window.View.UpdateReadyVersion); // only the banner went away, the update is still ready

        window.Releases.Publish(NewerTag);
        await window.View.CheckUpdatesAsync();

        Assert.Equal(NewerVersionText, window.View.UpdateReadyVersion);
        Assert.True(window.View.ShowUpdateBanner);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task The_banner_stays_while_an_installation_waits()
    {
        using var window = new TestWindow(withReleases: true);
        window.Releases.Publish(Tag);
        await window.View.CheckUpdatesAsync();
        window.View.DismissUpdateCommand.Execute(null);
        Assert.False(window.View.ShowUpdateBanner);

        // The state BeginInstallUpdate sets once the installer is on disk; set here so no installer is ever started.
        window.View.UpdateInstalling = true;

        Assert.True(window.View.ShowUpdateBanner);
        Assert.Contains("installation dès que l'assistant a fini", window.View.UpdateBannerText);
        Assert.Equal(0, window.GithubCalls);
    }

    [Fact]
    public async Task Tools_menu_shows_update_results_and_matches_the_live_control_point()
    {
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("/PersonalAssistant.VoiceChat.App;component/Themes/Theme.xaml", UriKind.Relative),
                    });
                    using var unconfigured = new TestWindow();
                    using var configured = new TestWindow(withReleases: true);
                    configured.View.AutoUpdate = false;
                    var window = new MainWindow { DataContext = unconfigured.View, Width = 1000, Height = 600 };
                    try
                    {
                        unconfigured.View.SideBarOpen = true;
                        unconfigured.View.ToolsExpanded = true;
                        unconfigured.View.ListPaneWidth = MainViewModel.MinListPaneWidth;
                        window.Show();
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        var button = (Button)window.FindName("ToolsUpdateButton");
                        var status = (TextBlock)window.FindName("ToolsUpdateStatus");
                        Assert.True(button.IsVisible, $"Window={window.IsVisible}, sidebar={unconfigured.View.SideBarOpen}, tools={unconfigured.View.ToolsExpanded}, button={button.Visibility}");
                        Assert.True(button.Focusable);
                        Assert.True(KeyboardNavigation.GetIsTabStop(button));
                        Assert.Equal(TextWrapping.Wrap, status.TextWrapping);
                        var statusPosition = status.TransformToAncestor(window).Transform(new Point(0, 0));
                        Assert.True(statusPosition.Y >= 0 && statusPosition.Y + status.ActualHeight <= window.ActualHeight);
                        Assert.Same(unconfigured.View.CheckUpdatesCommand, button.Command);
                        Invoke(button);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        await unconfigured.View.CheckUpdatesCommand.ExecutionTask!;
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Assert.Contains(UpdateChecker.MissingTokenText, status.Text);

                        configured.View.SideBarOpen = true;
                        configured.View.ToolsExpanded = true;
                        window.DataContext = configured.View;
                        var events = new ControlEventLog();
                        var adapter = new AssistantControlAdapter(configured.View, dispatcher, events);
                        await using var server = await ControlServer.StartAsync(0, "test-token", adapter, events);
                        await using var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
                        {
                            Endpoint = server.Endpoint,
                            TransportMode = HttpTransportMode.StreamableHttp,
                            AdditionalHeaders = new Dictionary<string, string> { ["Authorization"] = "Bearer test-token" },
                        }));

                        configured.Releases.Publish($"v{Running.Major}.{Running.Minor}.{Running.Build}");
                        Invoke(button);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        await configured.View.CheckUpdatesCommand.ExecutionTask!;
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Assert.Contains(UpdateChecker.UpToDateText, status.Text);

                        var pending = new TaskCompletionSource<ReleaseCheck>(TaskCreationOptions.RunContinuationsAsynchronously);
                        configured.Releases.PendingCheck = pending;
                        Invoke(button);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Assert.Equal("Vérification en cours…", status.Text);
                        pending.SetResult(new ReleaseCheck(ReleaseStatus.Timeout, null, null));
                        await configured.View.CheckUpdatesCommand.ExecutionTask!;
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Assert.Contains("délai dépassé", status.Text);

                        configured.Releases.PendingCheck = null;
                        configured.Releases.Publish(Tag);
                        Invoke(button);
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        await configured.View.CheckUpdatesCommand.ExecutionTask!;
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Assert.Contains(VersionText, status.Text);
                        Assert.True(configured.View.ShowUpdateBanner);
                        Assert.False(configured.View.UpdateInstalling);
                        var result = Json(await client.CallToolAsync("check_updates", new Dictionary<string, object?>()));
                        var state = Json(await client.CallToolAsync("get_state", new Dictionary<string, object?>()));
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        Assert.Equal("ready", result.GetProperty("outcome").GetString());
                        Assert.Equal(VersionText, state.GetProperty("updateReady").GetString());
                        Assert.Contains(state.GetProperty("updateStatus").GetString()!, status.Text);
                        Assert.True(configured.View.ShowUpdateBanner);
                        Assert.False(configured.View.UpdateInstalling);
                        var recorded = Json(await client.CallToolAsync("get_events", new Dictionary<string, object?> { ["after_seq"] = 0 }));
                        Assert.Contains(recorded.GetProperty("events").EnumerateArray(), e => e.GetProperty("type").GetString() == "update_available");
                        Assert.Equal(0, configured.GithubCalls);
                    }
                    finally
                    {
                        window.Close();
                    }
                    finished.SetResult();
                }
                catch (Exception e) { finished.SetException(e); }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await finished.Task.WaitAsync(TimeSpan.FromSeconds(60));
        thread.Join();
    }

    private static JsonElement Json(CallToolResult result)
    {
        if (result.StructuredContent is { } content) return JsonSerializer.SerializeToElement(content);
        return JsonDocument.Parse(Assert.IsType<TextContentBlock>(result.Content[0]).Text).RootElement;
    }

    private static void Invoke(Button button) =>
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
}
