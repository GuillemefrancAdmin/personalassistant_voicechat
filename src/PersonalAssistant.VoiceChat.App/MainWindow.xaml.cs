using System.Windows;
using PersonalAssistant.VoiceChat.App.ViewModels;

namespace PersonalAssistant.VoiceChat.App;

public partial class MainWindow : Window
{
    private readonly OwnedWindowHost<ToolsWindow> _tools;
    private readonly OwnedWindowHost<SettingsWindow> _settings;
    private readonly OwnedWindowHost<SetupWindow> _setup;
    private readonly OwnedWindowHost<CrashWindow> _crash;

    public MainWindow()
    {
        InitializeComponent();
        Themes.WindowAppearance.Attach(this);
        _tools = new OwnedWindowHost<ToolsWindow>(this, () => new ToolsWindow(), open => (DataContext as MainViewModel)?.NotifyToolsWindow(open));
        _settings = new OwnedWindowHost<SettingsWindow>(this, () => new SettingsWindow(), open => (DataContext as MainViewModel)?.NotifySettingsWindow(open));
        _setup = new OwnedWindowHost<SetupWindow>(this, () => new SetupWindow(), open => (DataContext as MainViewModel)?.NotifySetupWindow(open));
        _crash = new OwnedWindowHost<CrashWindow>(this, () => new CrashWindow(), _ => { });
        // The first start on this computer: « Mise en route » opens once the window is on screen.
        ContentRendered += (_, _) => (DataContext as MainViewModel)?.OpenSetupIfFirstStart();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old)
            {
                old.PlayingEntryChanged -= ScrollToEntry;
                old.ToolsWindowRequested -= _tools.Show;
                old.SettingsWindowRequested -= _settings.Show;
                old.SetupWindowRequested -= _setup.Show;
                old.CrashWindowRequested -= _crash.Show;
            }
            if (e.NewValue is MainViewModel vm)
            {
                vm.PlayingEntryChanged += ScrollToEntry;
                vm.ToolsWindowRequested += _tools.Show;
                vm.SettingsWindowRequested += _settings.Show;
                vm.SetupWindowRequested += _setup.Show;
                vm.CrashWindowRequested += _crash.Show;
            }
        };
    }

    /// <summary>The Outils window, if one is open.</summary>
    internal ToolsWindow? Tools => _tools.Current;
    internal SettingsWindow? SettingsWin => _settings.Current;
    internal SetupWindow? Setup => _setup.Current;
    internal CrashWindow? Crash => _crash.Current;

    /// <summary>The entry being replayed is scrolled into view.</summary>
    private void ScrollToEntry(ExchangeViewModel entry)
    {
        if (History.ItemContainerGenerator.ContainerFromItem(entry) is FrameworkElement container)
            container.BringIntoView();
    }
}
