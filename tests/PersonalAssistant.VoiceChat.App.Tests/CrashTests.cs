using System.IO;
using System.Windows;
using System.Windows.Threading;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Core.Diagnostics;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>Unexpected errors: the crash window, the banner after a fatal one (offered once), the report in Journal.</summary>
public sealed class CrashTests
{
    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static Exception Thrown(string message)
    {
        try { throw new InvalidOperationException(message); }
        catch (Exception e) { return e; }
    }

    [Fact]
    public Task The_crash_window_shows_the_report_continues_and_copies_it_without_keys() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            var events = new List<string>();
            t.View.Activity += (type, _) => events.Add(type);
            var path = CrashReport.Write(t.View.CrashDirectory, Thrown("click failed, Bearer secret-token-123"), CrashReport.Dispatcher, false,
                "0.1.51", "Windows", ["12:00 a line"], DateTimeOffset.Now);
            t.View.ReportCrash(path, showWindow: true);
            await Settle();
            Assert.True(main.Crash!.IsVisible);
            Assert.Contains("click failed", t.View.CrashText);
            Assert.DoesNotContain("secret-token-123", t.View.CrashText);
            Assert.Contains("crash_reported", events);
            Assert.Equal("InvalidOperationException: click failed, Bearer …", t.View.LastCrash!.Summary);

            string? copied = null;
            t.View.SetClipboard = text => copied = text;
            t.View.CopyCrashReportCommand.Execute(null);
            Assert.Equal(t.View.CrashText, copied);

            t.View.ContinueAfterCrashCommand.Execute(null);
            await Settle();
            Assert.Null(main.Crash);
            Assert.True(main.IsVisible); // the app goes on
        }
        finally { main.Close(); }
    });

    [Fact]
    public Task A_fatal_report_is_offered_once_and_opens_in_Journal() => WpfHost.RunAsync(async () =>
    {
        var root = Path.Combine(Path.GetTempPath(), "pa-vc-crash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "crashes"));
        try
        {
            var report = CrashReport.Write(Path.Combine(root, "crashes"), Thrown("the app ended"), CrashReport.Domain, true, "0.1.51", "Windows", [],
                DateTimeOffset.Now);
            using (var first = new TestWindow(root: root))
            {
                Assert.True(first.View.ShowCrashBanner);
                Assert.Equal(Path.GetFileName(report), first.View.CrashBanner!.Name);
                Assert.True(first.View.LastCrash!.Fatal);
                var main = new MainWindow { DataContext = first.View, Width = 1200, Height = 800 };
                try
                {
                    main.Show();
                    first.View.ViewCrashReportCommand.Execute(null); // « Voir le rapport »
                    await Settle();
                    Assert.False(first.View.ShowCrashBanner);
                    Assert.True(first.View.ToolsWindowOpen);
                    Assert.Equal(MainViewModel.LogView, first.View.ToolsView);
                    Assert.True(first.View.JournalShowsReport);
                    Assert.Contains("the app ended", first.View.JournalReport);
                    Assert.True(((FrameworkElement)main.Tools!.FindName("JournalReportView")).IsVisible);
                    first.View.ShowLogInJournalCommand.Execute(null);
                    await Settle();
                    Assert.True(((FrameworkElement)main.Tools!.FindName("JournalLogView")).IsVisible);
                }
                finally { main.Close(); }
            }
            using var second = new TestWindow(root: root);
            Assert.False(second.View.ShowCrashBanner); // offered once
            Assert.Contains("the app ended", second.View.LatestCrashReportText());
        }
        finally { Directory.Delete(root, true); }
    });
}
