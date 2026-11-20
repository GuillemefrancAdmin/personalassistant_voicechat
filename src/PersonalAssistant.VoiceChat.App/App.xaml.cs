using System.IO;
using System.Net.Http;
using System.Windows;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.App;

public partial class App : Application
{
    private MainViewModel? _viewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppLog.Initialize();
        var settingsDir = SettingsDirectory();
        var settings = AppSettings.Load(settingsDir);
        AppLog.Write($"settings from {settingsDir}: model={settings.LiteLlmModel} at {settings.LiteLlmBaseUrl}, errors={settings.Validate().Count}");
        // Settings are read once at startup: restart the app after changing .env.
        var llmHttp = new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(10) })
        {
            Timeout = TimeSpan.FromSeconds(300),
        };
        // Voice Studio closes idle keep-alive connections after a few seconds: never reuse one
        // that has been idle longer than that.
        var voiceHttp = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(2),
        })
        {
            Timeout = TimeSpan.FromSeconds(120),
        };
        _viewModel = new MainViewModel(settings, llmHttp, voiceHttp, UserPreferences.DefaultPath, settingsDir);
        var window = new MainWindow { DataContext = _viewModel };
        MainWindow = window;
        window.Show();
        _ = _viewModel.InitializeAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Dispose();
        base.OnExit(e);
    }

    /// <summary>The folder holding <c>.env</c>: the application folder, or the current folder
    /// when the app folder has none (e.g. <c>dotnet run</c> from the repository root).</summary>
    private static string SettingsDirectory()
    {
        var appDir = AppContext.BaseDirectory;
        if (File.Exists(Path.Combine(appDir, AppSettings.DotEnvFileName))) return appDir;
        var cwd = Environment.CurrentDirectory;
        return File.Exists(Path.Combine(cwd, AppSettings.DotEnvFileName)) ? cwd : appDir;
    }
}
