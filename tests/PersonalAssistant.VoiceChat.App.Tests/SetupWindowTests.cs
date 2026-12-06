using System.IO;
using System.Windows;
using System.Windows.Threading;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Setup;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>« Mise en route »: when it opens by itself, its steps through the window's commands, and what closing it
/// remembers. Real WPF windows on temporary folders.</summary>
public sealed class SetupWindowTests
{
    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    [Fact]
    public Task The_first_start_opens_it_and_closing_remembers_it_was_done() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow(firstStart: true);
        Assert.False(t.View.SetupDone);
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            await Settle();
            var setup = main.Setup!;
            Assert.True(setup.IsVisible);
            Assert.Same(main, setup.Owner);
            Assert.True(t.View.SetupOpen);
            Assert.Equal(SetupFlow.Microphone, t.View.SetupStep);
            Assert.True(t.MicrophoneStarts > 0); // the Micro step's meter listens

            setup.Close(); // ✕
            await Settle();
            Assert.False(t.View.SetupOpen);
            Assert.True(t.View.SetupDone);
            Assert.Null(main.Setup);
        }
        finally { main.Close(); }
        t.View.Dispose(); // saves
        Assert.True(UserPreferences.Load(t.PreferencesPath).SetupDone);
    });

    [Fact]
    public Task An_existing_install_does_not_show_it_and_Outils_opens_it_on_the_first_step() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            await Settle();
            Assert.Null(main.Setup);
            Assert.True(t.View.SetupDone);

            t.View.OpenSetupWindowCommand.Execute(null); // Outils › Mise en route
            await Settle();
            Assert.True(main.Setup!.IsVisible);
            Assert.Equal(SetupFlow.Microphone, t.View.SetupStep);
            Assert.False(t.View.SetupCanGoBack);

            t.View.SetupNextCommand.Execute(null);
            Assert.Equal(SetupFlow.Server, t.View.SetupStep);
            t.View.SetupSkipCommand.Execute(null); // « Passer » on Serveur
            Assert.Equal(SetupFlow.Voice, t.View.SetupStep);
            Assert.Equal(SetupFlow.Skipped, t.View.SetupSteps.Single(s => s.Id == SetupFlow.Server).Status);
            Assert.Equal(SetupFlow.Completed, t.View.SetupSteps.Single(s => s.Id == SetupFlow.Microphone).Status);
            t.View.SetupBackCommand.Execute(null);
            Assert.Equal(SetupFlow.Server, t.View.SetupStep);
            while (!t.View.SetupIsLast) t.View.SetupNextCommand.Execute(null);
            Assert.Equal(SetupFlow.Done, t.View.SetupStep);
            Assert.Equal([SetupFlow.Microphone, SetupFlow.Server, SetupFlow.Voice, SetupFlow.Google, SetupFlow.Done], t.View.SetupSteps.Select(s => s.Id)); // notebooks configured here

            var ended = new List<string>();
            t.View.Activity += (type, _) => { if (type.StartsWith("setup", StringComparison.Ordinal)) ended.Add(type); };
            t.View.SetupFinishCommand.Execute(null);
            await Settle();
            Assert.False(t.View.SetupOpen);
            Assert.Null(main.Setup);
            Assert.Equal(["setup_ended"], ended); // once, the window closing after it adds nothing
        }
        finally { main.Close(); }
    });

    [Fact]
    public Task The_server_step_shows_four_lines_after_the_checks() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1200, Height = 800 };
        try
        {
            main.Show();
            t.View.OpenSetupWindowCommand.Execute(null);
            t.View.SetupNextCommand.Execute(null);
            Assert.Equal(4, t.View.SetupServices.Count);
            for (var i = 0; i < 100 && t.View.SetupServices.Any(s => s.Status == SetupServiceLine.Checking); i++) await Task.Delay(100);
            Assert.Equal(["Modèle de réponse", "Transcription", "Voix", "Recherche web"], t.View.SetupServices.Select(s => s.Name));
            Assert.DoesNotContain(t.View.SetupServices, s => s.Status == SetupServiceLine.Checking);
            Assert.False(t.View.ToolsWindowOpen); // the checks run without opening Outils
        }
        finally { main.Close(); }
    });
}
