using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace PersonalAssistant.VoiceChat.App.Controls;

/// <summary>Makes a screen reader announce an element when it changes. WPF's <c>AutomationProperties.LiveSetting</c>
/// alone announces nothing: the element must raise <see cref="AutomationEvents.LiveRegionChanged"/>, which
/// <c>LiveRegion.Announce</c> does each time its text (a TextBlock's Text) or its accessible name changes, and each time
/// it becomes visible (a card that appears). It sets LiveSetting to Polite unless the element already asks for
/// Assertive.</summary>
public static class LiveRegion
{
    public static readonly DependencyProperty AnnounceProperty = DependencyProperty.RegisterAttached(
        "Announce", typeof(bool), typeof(LiveRegion), new PropertyMetadata(false, OnAnnounceChanged));

    public static bool GetAnnounce(DependencyObject d) => (bool)d.GetValue(AnnounceProperty);
    public static void SetAnnounce(DependencyObject d, bool value) => d.SetValue(AnnounceProperty, value);

    /// <summary>How many announcements were raised (tests read it; a screen reader need not be running).</summary>
    internal static int Raised { get; private set; }

    private static readonly DependencyPropertyDescriptor TextChanged =
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
    private static readonly DependencyPropertyDescriptor NameChanged =
        DependencyPropertyDescriptor.FromProperty(AutomationProperties.NameProperty, typeof(UIElement));

    private static void OnAnnounceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.Loaded -= OnLoaded;
        element.Unloaded -= OnUnloaded;
        Unwatch(element);
        if (e.NewValue is not true) return;
        if (AutomationProperties.GetLiveSetting(element) == AutomationLiveSetting.Off)
            AutomationProperties.SetLiveSetting(element, AutomationLiveSetting.Polite);
        element.Loaded += OnLoaded;
        element.Unloaded += OnUnloaded;
        if (element.IsLoaded) Watch(element);
    }

    private static void OnLoaded(object sender, RoutedEventArgs e) => Watch((FrameworkElement)sender);
    private static void OnUnloaded(object sender, RoutedEventArgs e) => Unwatch((FrameworkElement)sender);

    private static void Watch(FrameworkElement element)
    {
        Unwatch(element);
        element.IsVisibleChanged += OnVisibleChanged;
        if (element is TextBlock) TextChanged.AddValueChanged(element, OnChanged);
        NameChanged.AddValueChanged(element, OnChanged);
    }

    private static void Unwatch(FrameworkElement element)
    {
        element.IsVisibleChanged -= OnVisibleChanged;
        TextChanged.RemoveValueChanged(element, OnChanged);
        NameChanged.RemoveValueChanged(element, OnChanged);
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true) Raise((UIElement)sender);
    }

    private static void OnChanged(object? sender, EventArgs e)
    {
        if (sender is UIElement { IsVisible: true } element) Raise(element);
    }

    private static void Raise(UIElement element)
    {
        Raised++;
        if (!AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged)) return;
        var peer = UIElementAutomationPeer.FromElement(element) ?? UIElementAutomationPeer.CreatePeerForElement(element);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
