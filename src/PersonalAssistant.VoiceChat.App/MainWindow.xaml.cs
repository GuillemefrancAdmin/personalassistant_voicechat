using System.Windows;
using PersonalAssistant.VoiceChat.App.ViewModels;

namespace PersonalAssistant.VoiceChat.App;

public partial class MainWindow : Window
{
    private readonly OwnedWindowHost<ToolsWindow> _tools;
    private readonly OwnedWindowHost<SettingsWindow> _settings;

    public MainWindow()
    {
        InitializeComponent();
        Themes.WindowAppearance.Attach(this);
        _tools = new OwnedWindowHost<ToolsWindow>(this, () => new ToolsWindow(), open => (DataContext as MainViewModel)?.NotifyToolsWindow(open));
        _settings = new OwnedWindowHost<SettingsWindow>(this, () => new SettingsWindow(), open => (DataContext as MainViewModel)?.NotifySettingsWindow(open));
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old)
            {
                old.PlayingEntryChanged -= ScrollToEntry;
                old.ToolsWindowRequested -= _tools.Show;
                old.SettingsWindowRequested -= _settings.Show;
            }
            if (e.NewValue is MainViewModel vm)
            {
                vm.PlayingEntryChanged += ScrollToEntry;
                vm.ToolsWindowRequested += _tools.Show;
                vm.SettingsWindowRequested += _settings.Show;
            }
        };
    }

    /// <summary>The Outils window, if one is open.</summary>
    internal ToolsWindow? Tools => _tools.Current;
    internal SettingsWindow? SettingsWin => _settings.Current;

    /// <summary>The entry being replayed is scrolled into view.</summary>
    private void ScrollToEntry(ExchangeViewModel entry)
    {
        if (History.ItemContainerGenerator.ContainerFromItem(entry) is FrameworkElement container)
            container.BringIntoView();
    }
}
