using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PersonalAssistant.VoiceChat.App.Controls;

/// <summary>The window's small movements, all off when Windows animation effects are off (Paramètres › Accessibilité ›
/// Effets visuels): <c>Motion.Appear</c> fades and slides an element in each time it becomes visible (banners, cards),
/// and <c>Motion.Pulse</c> breathes its opacity while true (the Écouter button while listening, the typing dots), with
/// <c>Motion.PulseDelay</c> to stagger several. With animations off the element simply shows at its own opacity.</summary>
public static class Motion
{
    /// <summary>How long an appearance takes (the spec's 150–250 ms).</summary>
    public static readonly TimeSpan AppearDuration = TimeSpan.FromMilliseconds(200);

    /// <summary>One way of a pulse; it then comes back.</summary>
    public static readonly TimeSpan PulseDuration = TimeSpan.FromMilliseconds(750);

    /// <summary>Whether Windows lets apps animate (read each time a movement would start; replaced in tests).</summary>
    internal static Func<bool> AnimationsOn { get; set; } = () => SystemParameters.ClientAreaAnimation;

    // ── Appear ──

    public static readonly DependencyProperty AppearProperty = DependencyProperty.RegisterAttached(
        "Appear", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnAppearChanged));

    public static bool GetAppear(DependencyObject d) => (bool)d.GetValue(AppearProperty);
    public static void SetAppear(DependencyObject d, bool value) => d.SetValue(AppearProperty, value);

    private static void OnAppearChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.IsVisibleChanged -= OnVisibleChanged;
        if (e.NewValue is true) element.IsVisibleChanged += OnVisibleChanged;
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is FrameworkElement element && e.NewValue is true) PlayAppear(element);
    }

    /// <summary>Fades the element in from 0 and slides it up 8 px; nothing when animations are off.</summary>
    internal static void PlayAppear(FrameworkElement element)
    {
        if (!AnimationsOn()) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        // Only take the render transform when it is free: an element already transformed only fades.
        var slide = element.RenderTransform as TranslateTransform;
        if (slide is null && (element.RenderTransform is null || element.RenderTransform == Transform.Identity))
            element.RenderTransform = slide = new TranslateTransform();
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, AppearDuration) { EasingFunction = ease });
        slide?.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8, 0, AppearDuration) { EasingFunction = ease });
    }

    // ── Pulse ──

    public static readonly DependencyProperty PulseProperty = DependencyProperty.RegisterAttached(
        "Pulse", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnPulseChanged));

    public static bool GetPulse(DependencyObject d) => (bool)d.GetValue(PulseProperty);
    public static void SetPulse(DependencyObject d, bool value) => d.SetValue(PulseProperty, value);

    public static readonly DependencyProperty PulseDelayProperty = DependencyProperty.RegisterAttached(
        "PulseDelay", typeof(TimeSpan), typeof(Motion), new PropertyMetadata(TimeSpan.Zero));

    public static TimeSpan GetPulseDelay(DependencyObject d) => (TimeSpan)d.GetValue(PulseDelayProperty);
    public static void SetPulseDelay(DependencyObject d, TimeSpan value) => d.SetValue(PulseDelayProperty, value);

    // The elements loaded with Pulse on: re-applied when Windows animation effects are switched on or off.
    private static readonly HashSet<FrameworkElement> Pulsing = [];

    static Motion()
    {
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation)) RefreshPulses();
        };
    }

    /// <summary>Starts or stops every pulse shown, after the Windows setting changed.</summary>
    internal static void RefreshPulses()
    {
        foreach (var element in Pulsing.ToList()) ApplyPulse(element);
    }

    private static void OnPulseChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.Loaded -= OnPulseLoaded;
        element.Unloaded -= OnPulseUnloaded;
        if (e.NewValue is true)
        {
            element.Loaded += OnPulseLoaded;
            element.Unloaded += OnPulseUnloaded;
            if (element.IsLoaded) OnPulseLoaded(element, null);
        }
        else OnPulseUnloaded(element, null);
    }

    private static void OnPulseLoaded(object sender, RoutedEventArgs? e)
    {
        var element = (FrameworkElement)sender;
        Pulsing.Add(element);
        ApplyPulse(element);
    }

    private static void OnPulseUnloaded(object sender, RoutedEventArgs? e)
    {
        var element = (FrameworkElement)sender;
        Pulsing.Remove(element);
        StopPulse(element);
    }

    /// <summary>Breathes from the element's own opacity down to 35 % and back while animations are on; still otherwise.</summary>
    private static void ApplyPulse(FrameworkElement element)
    {
        if (!AnimationsOn()) { StopPulse(element); return; }
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
        {
            To = 0.35,
            Duration = PulseDuration,
            BeginTime = GetPulseDelay(element),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });
    }

    private static void StopPulse(FrameworkElement element) => element.BeginAnimation(UIElement.OpacityProperty, null);
}
