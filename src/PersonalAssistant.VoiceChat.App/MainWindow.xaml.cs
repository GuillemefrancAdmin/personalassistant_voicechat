using System.Windows;
using PersonalAssistant.VoiceChat.App.ViewModels;

namespace PersonalAssistant.VoiceChat.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old) old.PlayingEntryChanged -= ScrollToEntry;
            if (e.NewValue is MainViewModel vm) vm.PlayingEntryChanged += ScrollToEntry;
        };
    }

    /// <summary>The entry being replayed is scrolled into view.</summary>
    private void ScrollToEntry(ExchangeViewModel entry)
    {
        if (History.ItemContainerGenerator.ContainerFromItem(entry) is FrameworkElement container)
            container.BringIntoView();
    }
}
