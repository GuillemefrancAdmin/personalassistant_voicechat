using System.Windows;
using System.Windows.Media;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.Core.Audio;

namespace PersonalAssistant.VoiceChat.App.Controls;

/// <summary>32-bar level display: follows the microphone spectrum while active, and shows a
/// gentle idle wave otherwise.</summary>
public sealed class WaveformView : FrameworkElement
{
    private const int Bars = 32;
    private const double Gap = 3;

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(WaveformView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((WaveformView)d)._spectrum.Reset()));

    public static readonly DependencyProperty MicrophoneProperty = DependencyProperty.Register(
        nameof(Microphone), typeof(MicrophoneCapture), typeof(WaveformView));

    private readonly Spectrum _spectrum = new();
    private readonly float[] _samples = new float[Spectrum.FftSize];
    private readonly float[] _levels = new float[Bars];
    private static readonly Color Orange = Color.FromRgb(251, 146, 60);
    private static readonly Color Magenta = Color.FromRgb(217, 70, 239);
    private static readonly Color Slate = Color.FromRgb(148, 163, 184);

    public WaveformView()
    {
        Loaded += (_, _) => CompositionTarget.Rendering += OnRendering;
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public MicrophoneCapture? Microphone
    {
        get => (MicrophoneCapture?)GetValue(MicrophoneProperty);
        set => SetValue(MicrophoneProperty, value);
    }

    private void OnRendering(object? sender, EventArgs e) => InvalidateVisual();

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var barW = w / Bars - Gap;
        if (IsActive && Microphone is { } mic)
        {
            mic.CopyRecent(_samples);
            _spectrum.Compute(_samples, _levels);
            for (var i = 0; i < Bars; i++)
            {
                var v = _levels[i];
                var bh = Math.Max(4, v * h * 0.85);
                var x = i * (barW + Gap) + Gap / 2;
                var y = (h - bh) / 2;
                var brush = new LinearGradientBrush(
                    WithAlpha(Orange, 0.6 + v * 0.4), WithAlpha(Magenta, 0.5 + v * 0.5), 90);
                brush.Freeze();
                dc.DrawRoundedRectangle(brush, null, new Rect(x, y, Math.Max(1, barW), bh), 3, 3);
            }
        }
        else
        {
            // Idle state: gentle sine wave.
            var t = Environment.TickCount64 / 1200.0;
            for (var i = 0; i < Bars; i++)
            {
                var v = 0.15 + 0.1 * Math.Sin(t + i * 0.35);
                var bh = Math.Max(4, v * h * 0.5);
                var x = i * (barW + Gap) + Gap / 2;
                var y = (h - bh) / 2;
                var brush = new SolidColorBrush(WithAlpha(Slate, 0.25 + 0.1 * Math.Sin(t + i * 0.5)));
                brush.Freeze();
                dc.DrawRoundedRectangle(brush, null, new Rect(x, y, Math.Max(1, barW), bh), 3, 3);
            }
        }
    }

    private static Color WithAlpha(Color c, double a) =>
        Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);
}
