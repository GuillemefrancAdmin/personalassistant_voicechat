using System.IO;
using System.Net.Http;
using System.Windows;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.App.Themes;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Diagnostics;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App;

public partial class App : Application
{
    public const string AppName = "Personal Assistant Voicechat";

    /// <summary>The name of the single running copy (also Inno Setup's <c>AppMutex</c>, in installer/*.iss).</summary>
    public const string InstanceName = "PersonalAssistantVoiceChat";

    private MainViewModel? _viewModel;
    private ControlServer? _control;
    private TrayIcon? _tray;
    private SingleInstance? _instance;
    private bool _quitting;

    /// <summary>What changes the notification-area icon's tooltip or its « Mains libres » check.</summary>
    private static readonly HashSet<string> TrayProperties =
        [nameof(MainViewModel.TrayState), nameof(MainViewModel.StatusText), nameof(MainViewModel.Asleep), nameof(MainViewModel.Listening),
         nameof(MainViewModel.VadState), nameof(MainViewModel.IsProcessing), nameof(MainViewModel.IsRecording)];

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Only one copy per session: a second launch (the Start menu while the app is hidden in the notification area) asks the
        // running one to show its window and ends before it opens the microphone or the control point's port.
        _instance = new SingleInstance(InstanceName);
        // « Redémarrer »: the copy that started this one is quitting; wait for it instead of handing over to it.
        if (!_instance.IsFirst && e.Args.Contains(RestartArgument)) _instance.WaitForFirst(TimeSpan.FromSeconds(15));
        if (!_instance.IsFirst)
        {
            _instance.SignalFirst();
            _instance.Dispose();
            _instance = null;
            Shutdown();
            return;
        }
        // Closing the window hides it to the notification area (unless the setting is off): the app ends only on Quitter.
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        AppLog.Initialize();
        WatchForUnexpectedExit();
        var settingsDir = SettingsDirectory();
        // The « Serveur » view's edits (settings.env, next to the preferences) override .env and survive a reinstall.
        var overridesPath = Path.Combine(Path.GetDirectoryName(UserPreferences.DefaultPath)!, ServerSettingsEditor.OverridesFileName);
        var settings = AppSettings.Load(settingsDir, overridesPath);
        AppLog.Write($"settings from {settingsDir}: model={settings.LiteLlmModel} at {settings.LiteLlmBaseUrl}, errors={settings.Validate().Count}");
        // Settings are read once at startup: restart the app after changing .env.
        var llmHttp = HttpClients.Llm();
        var voiceHttp = HttpClients.Voice();
        _viewModel = new MainViewModel(settings, llmHttp, voiceHttp, UserPreferences.DefaultPath, settingsDir);
        TypeScale.Apply(); // Windows' text size, before the first window
        // The theme is on screen before the first window: no flash of the other one.
        ThemeService.Apply(_viewModel.Theme);
        _viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.Theme)) ThemeService.Apply(_viewModel.Theme);
        };
        ThemeService.AppliedChanged += _ => _viewModel.RefreshThemeApplied();
        _viewModel.LaunchedByRestart = e.Args.Contains(RestartArgument) && !e.Args.Contains(GreetArgument);
        var window = new MainWindow { DataContext = _viewModel };
        MainWindow = window;
        window.Show();
        StartTray(_viewModel, window);
        _ = _viewModel.InitializeAsync();
        _ = StartControlAsync(settings, _viewModel);
    }

    /// <summary>The icon in the notification area: it shows the window, listens or stops listening, and quits.</summary>
    private void StartTray(MainViewModel vm, Window window)
    {
        _tray = new TrayIcon(AppName);
        _instance?.Listen(() =>
        {
            AppLog.Write("another launch asked for the window");
            Dispatcher.BeginInvoke(() => ShowMainWindow(window));
        });
        _tray.ShowRequested += () => ShowMainWindow(window);
        _tray.ToggleListeningRequested += () => vm.ToggleListeningCommand.Execute(null);
        _tray.QuitRequested += () => vm.QuitCommand.Execute(null);
        vm.ShowWindowRequested += () => ShowMainWindow(window);
        vm.HideWindowRequested += () => HideToTray(vm, window);
        vm.QuitRequested += QuitApp;
        vm.RestartRequested += RestartApp;
        // ✕ and Alt+F4 hide the window while the setting is on; off, they close it as before, which ends the app.
        window.Closing += (_, e) =>
        {
            if (_quitting || !vm.MinimizeToTray) return;
            e.Cancel = true;
            HideToTray(vm, window);
        };
        window.Closed += (_, _) =>
        {
            AppLog.Write("exit: window closed");
            Shutdown();
        };
        window.StateChanged += (_, _) =>
        {
            if (window.WindowState == WindowState.Minimized && vm.MinimizeToTray) HideToTray(vm, window);
        };
        window.IsVisibleChanged += (_, _) => vm.WindowVisible = window.IsVisible;
        vm.TaskNotification += (title, text) => _tray?.Notify(title, text);
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is { } name && TrayProperties.Contains(name)) RefreshTray(vm);
        };
        RefreshTray(vm);
    }

    private void RefreshTray(MainViewModel vm) => _tray?.SetState(vm.TrayState, vm.Listening);

    /// <summary>Brings the window back in front, from the notification area or from behind other windows.</summary>
    private static void ShowMainWindow(Window window)
    {
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate();
        window.Topmost = true; // Windows only lets a window that was hidden come to the front this way
        window.Topmost = false;
        window.Focus();
    }

    /// <summary>Hides the window (and its taskbar button): the assistant goes on listening and speaking. The first time, the
    /// icon says so.</summary>
    private void HideToTray(MainViewModel vm, Window window)
    {
        window.Hide();
        if (vm.TrayNoticeShown) return;
        _tray?.Notify(AppName, Strings.App_LAssistantResteActifIci);
        vm.MarkTrayNoticeShown();
    }

    /// <summary>Quitter: the way out now that closing the window only hides it.</summary>
    private void QuitApp()
    {
        AppLog.Write("exit: Quitter");
        _quitting = true;
        Shutdown();
    }

    /// <summary>Started by « Redémarrer »: wait for the quitting copy's single-instance name.</summary>
    public const string RestartArgument = "--restart";
    /// <summary>With <see cref="RestartArgument"/>: a fresh start, so the greeting is said.</summary>
    public const string GreetArgument = "--greet";

    /// <summary>« Redémarrer »: starts a new copy, which waits for this one to end, then quits.</summary>
    private void RestartApp(bool greet)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, greet ? $"{RestartArgument} {GreetArgument}" : RestartArgument)
            {
                UseShellExecute = false,
                // The folder this copy read its .env from: started in the app folder, a copy run from elsewhere (dotnet run,
                // a build folder) found no .env, failed every request with 401 and could not speak its greeting.
                WorkingDirectory = SettingsDirectory(),
            });
        }
        catch (Exception ex)
        {
            AppLog.Write($"restart failed: {ex.Message}");
            return; // keep running rather than quit with nothing to replace it
        }
        QuitApp();
    }

    /// <summary>The local control point for an AI agent (CONTROL_MCP_ENABLED). A failure is shown in the
    /// settings panel and logged; the app goes on without it.</summary>
    private async Task StartControlAsync(AppSettings settings, MainViewModel vm)
    {
        if (!settings.ControlMcpEnabled) return;
        if (settings.ControlMcpToken.Length == 0)
        {
            vm.ControlStatus = Strings.App_ControlNoToken;
            return;
        }
        var events = new ControlEventLog();
        var adapter = new AssistantControlAdapter(vm, Dispatcher, events);
        try
        {
            _control = await ControlServer.StartAsync(settings.ControlMcpPort, settings.ControlMcpToken, adapter, events, AppLog.Write);
            vm.ControlStatus = _control.Endpoint.ToString();
            vm.ControlPortUp = true;
            AppLog.Write($"control point listening on {_control.Endpoint}");
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.Net.Sockets.SocketException)
        {
            vm.ControlStatus = string.Format(Strings.App_NAPasPuDemarrer, settings.ControlMcpPort, e.Message);
            AppLog.Write($"control point failed to start: {e.Message}");
        }
    }

    /// <summary>The app sometimes ended with nothing in the log or in Windows' event log (2026-11-29): every way out now
    /// leaves a line, so the next one shows whether it was a clean shutdown and from where, an unhandled error, or a kill
    /// from outside (no « exit » line at all).</summary>
    private void WatchForUnexpectedExit()
    {
        // An error on the window's thread does not close the app: a report is written and the crash window opens, unless
        // the same error keeps coming back (then the app ends, leaving the report for the next start).
        DispatcherUnhandledException += (_, e) =>
        {
            var survive = _crashGuard.MaySurvive(e.Exception);
            AppLog.Write($"{(survive ? "unhandled UI error (survived)" : "exit: unhandled UI error, repeating")}: {e.Exception}");
            var path = WriteCrash(e.Exception, CrashReport.Dispatcher, fatal: !survive);
            if (!survive) return;
            e.Handled = true;
            try { if (path is not null) _viewModel?.ReportCrash(path, showWindow: true); }
            catch (Exception shown) { AppLog.Write($"crash window failed: {shown.Message}"); }
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            AppLog.Write($"exit: unhandled error (terminating={e.IsTerminating}): {e.ExceptionObject}");
            if (e.ExceptionObject is Exception ex) WriteCrash(ex, CrashReport.Domain, fatal: e.IsTerminating);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Write($"unobserved task error: {e.Exception.GetBaseException()}");
            e.SetObserved(); // never fatal: logged and reported
            if (WriteCrash(e.Exception, CrashReport.Task, fatal: false) is { } path)
                Dispatcher.BeginInvoke(() => _viewModel?.ReportCrash(path, showWindow: false));
        };
        SessionEnding += (_, e) => AppLog.Write($"exit: Windows session ending ({e.ReasonSessionEnding})");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => AppLog.Write($"exit: process exit (code {Environment.ExitCode})");
    }

    private readonly CrashGuard _crashGuard = new();

    /// <summary>Writes a crash report next to the log (keys removed); never throws. Returns its path, or null.</summary>
    private string? WriteCrash(Exception e, string origin, bool fatal)
    {
        try
        {
            IEnumerable<string> secrets = _viewModel is { } vm ? LogRedaction.SecretValues(vm.Settings) : [];
            var path = CrashReport.Write(AppLog.Directory, e, origin, fatal, MainViewModel.AppBuild,
                System.Runtime.InteropServices.RuntimeInformation.OSDescription,
                AppLogReader.Tail(AppLog.LogPath, CrashReport.LogLines).Reverse().ToList(), DateTimeOffset.Now, secrets);
            AppLog.Write($"crash report written: {path}");
            return path;
        }
        catch (Exception failed)
        {
            AppLog.Write($"crash report not written: {failed.Message}");
            return null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppLog.Write($"exit: OnExit (code {e.ApplicationExitCode}, quitting={_quitting})");
        _tray?.Dispose();
        if (_control is not null)
        {
            try { _control.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2)); }
            catch (AggregateException) { /* closing anyway */ }
        }
        _viewModel?.Dispose(); // the microphone and the control port are free before the name is (« Redémarrer » waits for it)
        _instance?.Dispose();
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
