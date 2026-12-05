using System.Windows;
using PersonalAssistant.VoiceChat.App.ViewModels;

namespace PersonalAssistant.VoiceChat.App;

public partial class MainWindow : Window
{
    private ToolsWindow? _tools;
    private bool _toolsHiddenWithOwner;

    public MainWindow()
    {
        InitializeComponent();
        Themes.WindowAppearance.Attach(this);
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old)
            {
                old.PlayingEntryChanged -= ScrollToEntry;
                old.ToolsWindowRequested -= ShowTools;
            }
            if (e.NewValue is MainViewModel vm)
            {
                vm.PlayingEntryChanged += ScrollToEntry;
                vm.ToolsWindowRequested += ShowTools;
            }
        };
        // Outils never stays behind a hidden main window (close to the notification area): it goes with it and comes back with it.
        IsVisibleChanged += (_, _) =>
        {
            if (_tools is null) return;
            if (!IsVisible && _tools.IsVisible)
            {
                _toolsHiddenWithOwner = true;
                _tools.Hide();
            }
            else if (IsVisible && _toolsHiddenWithOwner)
            {
                _toolsHiddenWithOwner = false;
                _tools.Show();
            }
        };
        Closed += (_, _) => _tools?.Close();
    }

    /// <summary>The Tools window, if one is open.</summary>
    internal ToolsWindow? Tools => _tools;

    /// <summary>The wrench and the agent's tools_window: one Outils window, created over this one the first time and brought
    /// to the front afterwards (true), or closed (false).</summary>
    private void ShowTools(bool open)
    {
        if (!open)
        {
            _tools?.Close();
            return;
        }
        if (!IsVisible) return; // nothing to put it over; the owner shows it again with its own window
        if (_tools is { } existing)
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        var tools = new ToolsWindow { Owner = this, DataContext = DataContext };
        _tools = tools;
        tools.Closed += (_, _) =>
        {
            _tools = null;
            _toolsHiddenWithOwner = false;
            (DataContext as MainViewModel)?.NotifyToolsWindow(false);
        };
        tools.Show();
        (DataContext as MainViewModel)?.NotifyToolsWindow(true);
        tools.Activate();
    }

    /// <summary>The entry being replayed is scrolled into view.</summary>
    private void ScrollToEntry(ExchangeViewModel entry)
    {
        if (History.ItemContainerGenerator.ContainerFromItem(entry) is FrameworkElement container)
            container.BringIntoView();
    }
}
