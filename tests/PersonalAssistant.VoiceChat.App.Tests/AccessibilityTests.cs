using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PersonalAssistant.VoiceChat.App.Controls;
using PersonalAssistant.VoiceChat.App.ViewModels;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>Keyboard and screen reader use: every control a user can reach has a name a screen reader can say and a
/// visible focus ring, Tab goes side bar → centre → history, and the status line and the error card are announced.
/// Real windows on temporary folders.</summary>
public sealed partial class AccessibilityTests
{
    /// <summary>A record's own ToString: « SetupStepItem { Id = microphone, … } ».</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^\w+ \{ \w+ = ")]
    private static partial System.Text.RegularExpressions.Regex RecordText();

    private static async Task Settle()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    /// <summary>The controls a keyboard user lands on: buttons, toggles, list items, text and choice boxes, shown.</summary>
    private static IEnumerable<System.Windows.Controls.Control> Reachable(Window window) =>
        Descendants(window).OfType<System.Windows.Controls.Control>()
            .Where(c => c is ButtonBase or ListBoxItem or TextBox or ComboBox or Slider or PasswordBox)
            .Where(c => c.IsVisible && c.Focusable && KeyboardNavigation.GetIsTabStop(c));

    /// <summary>A name a screen reader can say: some letter or digit, not only an icon glyph or a ✕.</summary>
    private static bool Speakable(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Any(ch => char.IsLetterOrDigit(ch) && ch is < '' or > '');

    private static string Describe(System.Windows.Controls.Control c) =>
        $"{c.GetType().Name} {(string.IsNullOrEmpty(c.Name) ? AutomationProperties.GetAutomationId(c) : c.Name)} « {(c as ContentControl)?.Content} »";

    /// <summary>The control shows a ring when focused from the keyboard. A control drawn by the Fluent theme's own
    /// template keeps the theme's focus visual; a custom template must use the app's FocusRing (or FocusRingRound) or
    /// draw its own on IsKeyboardFocused.</summary>
    private static bool HasFocusRing(System.Windows.Controls.Control c, Style ring, Style round)
    {
        if (c.Template?.Triggers.OfType<Trigger>().Any(t => t.Property == UIElement.IsKeyboardFocusedProperty) == true) return true;
        if (c.FocusVisualStyle is not { } style) return false;
        if (style == ring || style == round) return true;
        return c.Template is { } template && template == TemplateOf(c.TryFindResource(c.GetType()) as Style);
    }

    /// <summary>The template a style (or the style it is based on) sets.</summary>
    private static ControlTemplate? TemplateOf(Style? style)
    {
        for (; style is not null; style = style.BasedOn)
            if (style.Setters.OfType<Setter>().FirstOrDefault(s => s.Property == System.Windows.Controls.Control.TemplateProperty) is { } setter)
                return setter.Value as ControlTemplate;
        return null;
    }

    private static List<string> Problems(Window window)
    {
        var ring = (Style)window.FindResource("FocusRing");
        var round = (Style)window.FindResource("FocusRingRound");
        var problems = new List<string>();
        foreach (var c in Reachable(window))
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(c);
            var name = peer?.GetName();
            // A text box is named by its label (LabeledBy) or its own name; its typed text is not a name.
            if (!Speakable(name) && !(c is TextBox && AutomationProperties.GetLabeledBy(c) is not null))
                problems.Add($"no name: {Describe(c)}");
            if (c is ButtonBase or ListBoxItem && !HasFocusRing(c, ring, round))
                problems.Add($"no focus ring: {Describe(c)}");
        }
        // A list row a screen reader would read as a .NET type name (an item without a ToString or a name).
        // Every list's items, shown or not: a screen reader names a row by its item's ToString.
        foreach (var list in Descendants(window).OfType<ItemsControl>())
            foreach (var item in list.Items)
                if (item is not UIElement && item?.ToString() is { } text && (text.Contains("PersonalAssistant.VoiceChat", StringComparison.Ordinal) || RecordText().IsMatch(text)))
                    problems.Add($"type name read aloud: an item of {list.Name} « {text} »");
        // Rows are the list's automation children (item peers), named by the item's ToString.
        foreach (var list in Descendants(window).OfType<ItemsControl>().Where(e => e.IsVisible))
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(list);
            peer?.ResetChildrenCache(); // the peer is kept between calls: drop rows of items since replaced
            foreach (var row in peer?.GetChildren() ?? [])
                if (row.GetName() is { } said && (said.Contains("PersonalAssistant.VoiceChat", StringComparison.Ordinal) || RecordText().IsMatch(said)))
                    problems.Add($"type name read aloud: a row of {list.Name} « {said} »");
        }
        return problems;
    }

    [Fact]
    public Task Every_control_of_every_window_has_a_name_and_a_focus_ring() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        AboutTests.WriteDocs(System.IO.Path.Combine(t.Root, "app")); // « À propos » with its components and changelog
        var main = new MainWindow { DataContext = t.View, Width = 1300, Height = 900 };
        try
        {
            main.Show();
            await Settle();
            var problems = new List<string>();
            foreach (var view in new[] { MainViewModel.ConversationsView, MainViewModel.AssistantView, MainViewModel.VoicesView })
            {
                t.View.ShowSideViewCommand.Execute(view);
                await Settle();
                problems.AddRange(Problems(main).Select(p => $"main {view}: " + p));
            }

            foreach (var page in new[] { MainViewModel.ListeningPage, MainViewModel.AnswerPage, MainViewModel.WebPage,
                         MainViewModel.AppearancePage, MainViewModel.UpdatesPage })
            {
                t.View.OpenSettingsPage(page);
                await Settle();
                problems.AddRange(Problems(main.SettingsWin!).Select(p => $"Réglages {page}: " + p));
            }
            foreach (var view in new[] { MainViewModel.ServerView, MainViewModel.DiagnosticsView, MainViewModel.LogView, MainViewModel.AboutView })
            {
                t.View.OpenTool(view);
                await Settle();
                problems.AddRange(Problems(main.Tools!).Select(p => $"Outils {view}: " + p));
            }
            t.View.OpenSetupWindowCommand.Execute(null);
            await Settle();
            while (true)
            {
                problems.AddRange(Problems(main.Setup!).Select(p => $"Mise en route {t.View.SetupStep}: " + p));
                if (t.View.SetupIsLast) break;
                t.View.SetupNextCommand.Execute(null);
                await Settle();
            }
            Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()));
        }
        finally
        {
            main.Setup?.Close();
            main.Tools?.Close();
            main.SettingsWin?.Close();
            main.Close();
        }
    });

    [Fact]
    public Task Tab_goes_through_the_side_bar_then_the_centre_then_the_history_pane() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1300, Height = 900 };
        try
        {
            main.Show();
            main.Activate();
            await Settle();
            var layout = (Grid)main.Content;
            int Column(DependencyObject d)
            {
                while (d is not null && VisualTreeHelper.GetParent(d) != layout) d = VisualTreeHelper.GetParent(d);
                return d is UIElement e ? Grid.GetColumn(e) : -1;
            }

            IInputElement? Focused() => FocusManager.GetFocusedElement(main);
            Assert.True(main.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)));
            var first = Focused();
            var columns = new List<int>();
            var stops = new List<(int Column, double Y, string What)>();
            var unnamed = new List<string>();
            for (var i = 0; i < 400; i++)
            {
                if (Focused() is FrameworkElement focused && Column(focused) is var col and >= 0)
                {
                    columns.Add(col);
                    var name = UIElementAutomationPeer.CreatePeerForElement(focused)?.GetName();
                    stops.Add((col, focused.TranslatePoint(new Point(0, 0), main).Y, $"{focused.GetType().Name} « {name} »"));
                    if (!Speakable(name)) unnamed.Add($"{focused.GetType().Name} in column {col}");
                }
                ((UIElement)Focused()!).MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                await Dispatcher.Yield(DispatcherPriority.Input);
                if (Focused() == first) break;
            }
            Assert.Equal(first, Focused()); // a full turn, no trap
            var order = columns.Distinct().ToList();
            Assert.Equal(order.OrderBy(c => c), order); // never back to an earlier region
            Assert.Contains(1, order); // side bar
            Assert.Contains(3, order); // centre
            Assert.Contains(5, order); // history
            Assert.True(unnamed.Count == 0, "tab stops without a name: " + string.Join(", ", unnamed));
            // Within a region, top to bottom (a row of controls side by side shares its Y).
            for (var i = 1; i < stops.Count; i++)
                if (stops[i].Column == stops[i - 1].Column)
                    Assert.True(stops[i].Y >= stops[i - 1].Y - 2, $"Tab goes up from {stops[i - 1].What} (y {stops[i - 1].Y:0}) to {stops[i].What} (y {stops[i].Y:0})");
        }
        finally { main.Close(); }
    });

    [Fact]
    public Task The_status_line_and_the_error_card_are_announced() => WpfHost.RunAsync(async () =>
    {
        using var t = new TestWindow();
        var main = new MainWindow { DataContext = t.View, Width = 1300, Height = 900 };
        try
        {
            main.Show();
            await Settle();
            var card = (FrameworkElement)main.FindName("ErrorCard");
            var status = (FrameworkElement)main.FindName("StatusLine");
            Assert.True(LiveRegion.GetAnnounce(card) && LiveRegion.GetAnnounce(status));
            Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(card));
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(status));

            var before = LiveRegion.Raised;
            t.View.Error = "Le serveur ne répond pas";
            await Settle();
            Assert.True(card.IsVisible);
            Assert.True(LiveRegion.Raised > before);
            var name = AutomationProperties.GetName(card);
            Assert.Contains(t.View.CurrentError!.Title, name);
            if (!string.IsNullOrWhiteSpace(t.View.CurrentError.Hint)) Assert.Contains(t.View.CurrentError.Hint, name);

            before = LiveRegion.Raised;
            t.View.IsProcessing = true; // the status line changes
            await Settle();
            Assert.True(LiveRegion.Raised > before);
            t.View.IsProcessing = false;
        }
        finally { main.Close(); }
    });
}
