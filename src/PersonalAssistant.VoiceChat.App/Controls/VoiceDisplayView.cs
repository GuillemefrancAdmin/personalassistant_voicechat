using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.Core.Audio;
using PersonalAssistant.VoiceChat.Core.Face;

namespace PersonalAssistant.VoiceChat.App.Controls;

/// <summary>The assistant as a presence instead of a head: <c>eye</c> (a glowing lens in a dark metal ring), <c>orb</c>
/// (a sphere of light whose surface ripples with the voice) or <c>ring</c> (spectrum bars around a dark centre). All three
/// show the face's four states: speaking follows the loudness of the voice being heard (<see cref="PlaybackEngine.MouthTrack"/>,
/// read at the moment being heard, so the light is in time with the sound), listening follows the microphone in a cool cyan,
/// thinking moves without any sound (an arc or a swirl), idle breathes. Drawn on the processor with plain WPF drawing, like
/// <see cref="WaveformView"/>: no shader, no image, nothing drawn while the window is minimised or the control is hidden.
/// The motion maths (<see cref="VoiceDisplayMotion"/>) and the colours (<see cref="VoiceDisplayColors"/>) are in Core.</summary>
public sealed class VoiceDisplayView : FrameworkElement
{
    public static readonly DependencyProperty DisplayStyleProperty = DependencyProperty.Register(
        nameof(DisplayStyle), typeof(string), typeof(VoiceDisplayView), new FrameworkPropertyMetadata(VoiceDisplays.Eye, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ColorIdProperty = DependencyProperty.Register(
        nameof(ColorId), typeof(string), typeof(VoiceDisplayView), new FrameworkPropertyMetadata(VoiceDisplayColors.Auto, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty PlaybackProperty = DependencyProperty.Register(
        nameof(Playback), typeof(PlaybackEngine), typeof(VoiceDisplayView));
    public static readonly DependencyProperty MicrophoneProperty = DependencyProperty.Register(
        nameof(Microphone), typeof(MicrophoneCapture), typeof(VoiceDisplayView));
    public static readonly DependencyProperty IsRecordingProperty = DependencyProperty.Register(
        nameof(IsRecording), typeof(bool), typeof(VoiceDisplayView));
    public static readonly DependencyProperty IsSpeechDetectedProperty = DependencyProperty.Register(
        nameof(IsSpeechDetected), typeof(bool), typeof(VoiceDisplayView));
    public static readonly DependencyProperty IsProcessingProperty = DependencyProperty.Register(
        nameof(IsProcessing), typeof(bool), typeof(VoiceDisplayView));

    /// <summary>"eye", "orb" or "ring" (not <c>Style</c>, which is a WPF property).</summary>
    public string DisplayStyle { get => (string)GetValue(DisplayStyleProperty); set => SetValue(DisplayStyleProperty, value); }
    /// <summary>"auto", "red", "amber", "blue", "violet" or "green".</summary>
    public string ColorId { get => (string)GetValue(ColorIdProperty); set => SetValue(ColorIdProperty, value); }
    public PlaybackEngine? Playback { get => (PlaybackEngine?)GetValue(PlaybackProperty); set => SetValue(PlaybackProperty, value); }
    public MicrophoneCapture? Microphone { get => (MicrophoneCapture?)GetValue(MicrophoneProperty); set => SetValue(MicrophoneProperty, value); }
    public bool IsRecording { get => (bool)GetValue(IsRecordingProperty); set => SetValue(IsRecordingProperty, value); }
    public bool IsSpeechDetected { get => (bool)GetValue(IsSpeechDetectedProperty); set => SetValue(IsSpeechDetectedProperty, value); }
    public bool IsProcessing { get => (bool)GetValue(IsProcessingProperty); set => SetValue(IsProcessingProperty, value); }

    private const double FramePeriod = 1.0 / 60;
    private const int RingBars = 48;
    private const int OrbPoints = 72;

    private readonly VoiceDisplayMotion _motion = new();
    private readonly Spectrum _spectrum = new();
    private readonly float[] _samples = new float[Spectrum.FftSize];
    private readonly float[] _bands = new float[32];
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private bool _active, _animations = true, _idleSkip;
    private int _frames;
    private double _listen, _lastNow;
    private Window? _window;

    // Cached pens of the ring (rebuilt when the colours or the size change).
    private (Rgb Primary, Rgb Accent, double Thickness) _penKey;
    private Pen[] _pens = [];

    // Brushes that never change. The housing is a light brushed grey, so the lens reads on both themes.
    private static readonly Brush MetalBrush = Frozen(new LinearGradientBrush(
        [new GradientStop(Color.FromRgb(226, 228, 233), 0), new GradientStop(Color.FromRgb(150, 154, 163), 0.45), new GradientStop(Color.FromRgb(196, 199, 206), 1)],
        new Point(0.15, 0), new Point(0.85, 1)));
    private static readonly Brush BevelBrush = Frozen(new LinearGradientBrush(
        [new GradientStop(Color.FromRgb(70, 73, 80), 0), new GradientStop(Color.FromRgb(128, 132, 141), 1)],
        new Point(0.2, 0), new Point(0.8, 1)));
    private static readonly Brush GlassBrush = Frozen(new RadialGradientBrush(
        [new GradientStop(Color.FromRgb(16, 16, 20), 0), new GradientStop(Color.FromRgb(2, 2, 3), 1)])
        { GradientOrigin = new Point(0.4, 0.35) });
    private static readonly Brush SpecularBrush = Frozen(new RadialGradientBrush(
        [new GradientStop(Color.FromArgb(120, 255, 255, 255), 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1)]));
    private static readonly Brush DiscBrush = Frozen(new RadialGradientBrush(
        [new GradientStop(Color.FromRgb(14, 14, 18), 0), new GradientStop(Color.FromRgb(5, 5, 7), 1)]));

    public VoiceDisplayView()
    {
        IsHitTestVisible = false;
        System.Windows.Automation.AutomationProperties.SetName(this, "Affichage de la voix de l'assistant");
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is not null) _window.StateChanged += OnWindowStateChanged;
            UpdateActive();
        };
        Unloaded += (_, _) =>
        {
            if (_window is not null) _window.StateChanged -= OnWindowStateChanged;
            _window = null;
            UpdateActive();
        };
        IsVisibleChanged += (_, _) => UpdateActive();
    }

    private void OnWindowStateChanged(object? sender, EventArgs e) => UpdateActive();

    /// <summary>Draw only while loaded, visible and not minimised.</summary>
    private void UpdateActive()
    {
        var want = IsLoaded && IsVisible && _window is { WindowState: not WindowState.Minimized };
        _animations = SystemParameters.ClientAreaAnimation;
        if (want == _active) return;
        _active = want;
        if (want) CompositionTarget.Rendering += OnRendering;
        else CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        // Idle only breathes: half the frames are enough.
        if (++_frames % 90 == 0) _animations = SystemParameters.ClientAreaAnimation;
        if (IsIdle() && (_idleSkip = !_idleSkip)) return;
        InvalidateVisual();
    }

    private bool IsIdle() => !IsRecording && !IsSpeechDetected && !IsProcessing && Playback?.MouthTrack.Read(Playback.HeardClock, Playback.SampleRate).AssistantRecent != true;

    /// <summary>The loudness of the microphone (0 to 1), and the 32 bands it was made from.</summary>
    private double MicrophoneLevel()
    {
        if (Microphone is not { } mic) { Array.Clear(_bands); return 0; }
        mic.CopyRecent(_samples);
        _spectrum.Compute(_samples, _bands);
        double sum = 0;
        foreach (var b in _bands) sum += b;
        return Math.Clamp(sum / _bands.Length * 1.5, 0, 1);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var now = _clock.Elapsed.TotalSeconds;

        var heard = MouthSnapshot.Silent;
        if (Playback is { } playback)
        {
            var ahead = (long)(FramePeriod * playback.SampleRate);
            heard = playback.MouthTrack.Read(playback.HeardClock + ahead, playback.SampleRate);
        }
        var state = FaceStates.Choose(heard, IsRecording, IsSpeechDetected, IsProcessing);
        var level = state switch
        {
            FaceState.Listening => MicrophoneLevel(),
            FaceState.Speaking => heard.Openness,
            _ => 0,
        };
        var frame = _motion.Update(state, level, now, _animations);

        var dt = Math.Clamp(now - _lastNow, 0, 0.25);
        _lastNow = now;
        _listen += ((state == FaceState.Listening ? 1.0 : 0.0) - _listen) * (1 - Math.Exp(-dt / 0.15));

        var style = DisplayStyle;
        var palette = state == FaceState.Listening
            ? new DisplayPalette(VoiceDisplayColors.Listening, VoiceDisplayColors.Listening.Lighter(0.5))
            : VoiceDisplayColors.Palette(style, ColorId);
        palette = new DisplayPalette(palette.Primary.Lighter(0.3 * frame.Think), palette.Accent.Lighter(0.3 * frame.Think));

        switch (style)
        {
            case VoiceDisplays.Orb: DrawOrb(dc, w, h, frame, palette); break;
            case VoiceDisplays.Ring: DrawRing(dc, w, h, frame, palette); break;
            default: DrawEye(dc, w, h, frame, palette); break;
        }
    }

    // ---- Œil ----------------------------------------------------------------------------------------------------

    private void DrawEye(DrawingContext dc, double w, double h, DisplayFrame f, DisplayPalette p)
    {
        var c = new Point(w / 2, h / 2);
        var radius = Math.Min(w, h) / 2 * 0.80;

        dc.DrawEllipse(Frozen(new RadialGradientBrush(
            [new GradientStop(Alpha(p.Primary, 0.42 * f.Light), 0.5), new GradientStop(Alpha(p.Primary, 0), 1)])),
            null, c, radius * 1.22, radius * 1.22);
        dc.DrawEllipse(MetalBrush, null, c, radius, radius);
        dc.DrawEllipse(BevelBrush, null, c, radius * 0.88, radius * 0.88);
        dc.DrawEllipse(GlassBrush, null, c, radius * 0.82, radius * 0.82);

        var iris = radius * 0.60 * f.Scale * (1 - 0.22 * _listen);
        dc.DrawEllipse(Frozen(new RadialGradientBrush(
            [
                new GradientStop(Alpha(p.Accent, 0.55 + 0.45 * f.Light), 0),
                new GradientStop(Alpha(p.Primary, 0.95), 0.22),
                new GradientStop(Alpha(p.Primary, 0.30 + 0.5 * f.Light), 0.65),
                new GradientStop(Alpha(p.Primary, 0), 1),
            ])), null, c, iris, iris);
        dc.DrawEllipse(Frozen(new SolidColorBrush(Alpha(new Rgb(255, 255, 255), 0.35 + 0.6 * f.Light))), null, c, iris * 0.14, iris * 0.14);
        dc.DrawEllipse(SpecularBrush, null, new Point(c.X - radius * 0.28, c.Y - radius * 0.34), radius * 0.13, radius * 0.07);

        if (f.Think > 0.02)
        {
            var arc = Arc(c, radius * 0.74, f.Spin, Math.PI * 0.4);
            var pen = new Pen(Frozen(new SolidColorBrush(Alpha(p.Accent, 0.85 * f.Think))), Math.Max(2, radius * 0.025)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            dc.DrawGeometry(null, pen, arc);
        }
    }

    // ---- Orbe ---------------------------------------------------------------------------------------------------

    private static double Wave(double angle, double ripple) =>
        (Math.Sin(4 * angle + ripple) + 0.6 * Math.Sin(6 * angle - 1.3 * ripple) + 0.4 * Math.Sin(3 * angle + 0.7 * ripple)) / 2;

    private static void DrawOrb(DrawingContext dc, double w, double h, DisplayFrame f, DisplayPalette p)
    {
        var c = new Point(w / 2, h / 2);
        var radius = Math.Min(w, h) / 2 * 0.74;

        dc.DrawEllipse(Frozen(new RadialGradientBrush(
            [new GradientStop(Alpha(p.Primary, 0.22 + 0.4 * f.Light), 0.45), new GradientStop(Alpha(p.Primary, 0), 1)])),
            null, c, radius * 1.35, radius * 1.35);

        // A sphere at rest: the surface only ripples as the light rises with the voice.
        var amplitude = 0.012 + 0.09 * Math.Max(0, f.Light - 0.2);
        var blob = new StreamGeometry();
        using (var ctx = blob.Open())
        {
            for (var i = 0; i < OrbPoints; i++)
            {
                var angle = 2 * Math.PI * i / OrbPoints;
                var r = radius * f.Scale * (1 + amplitude * Wave(angle, f.Ripple));
                var pt = new Point(c.X + Math.Cos(angle) * r, c.Y + Math.Sin(angle) * r);
                if (i == 0) ctx.BeginFigure(pt, true, true);
                else ctx.LineTo(pt, false, true);
            }
        }
        blob.Freeze();

        // Thinking swirls the light inside the sphere.
        var origin = new Point(0.5 + 0.2 * f.Think * Math.Cos(f.Spin), 0.5 + 0.2 * f.Think * Math.Sin(f.Spin));
        if (f.Think < 0.001) origin = new Point(0.38, 0.34);
        var fill = new RadialGradientBrush(
            [
                new GradientStop(Alpha(p.Accent, 0.95), 0),
                new GradientStop(Alpha(p.Primary, 0.92), 0.55),
                new GradientStop(Alpha(Dim(p.Primary, 0.35), 0.95), 1),
            ])
        { GradientOrigin = origin, Center = new Point(0.5, 0.5), RadiusX = 0.62, RadiusY = 0.62 };
        fill.Freeze();
        dc.DrawGeometry(fill, null, blob);
        dc.DrawEllipse(SpecularBrush, null, new Point(c.X - radius * 0.32, c.Y - radius * 0.38), radius * 0.30, radius * 0.18);
    }

    // ---- Anneau -------------------------------------------------------------------------------------------------

    private void EnsurePens(DisplayPalette p, double thickness)
    {
        thickness = Math.Round(thickness, 1);
        if (_pens.Length == RingBars && _penKey == (p.Primary, p.Accent, thickness)) return;
        _penKey = (p.Primary, p.Accent, thickness);
        _pens = new Pen[RingBars];
        for (var i = 0; i < RingBars; i++)
        {
            var t = Math.Abs(i - RingBars / 2.0) / (RingBars / 2.0); // 0 at the bottom, 1 at the top
            var colour = Mix(p.Primary, p.Accent, 1 - t);
            var pen = new Pen(Frozen(new SolidColorBrush(Color.FromRgb(colour.R, colour.G, colour.B))), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            pen.Freeze();
            _pens[i] = pen;
        }
    }

    private void DrawRing(DrawingContext dc, double w, double h, DisplayFrame f, DisplayPalette p)
    {
        var c = new Point(w / 2, h / 2);
        var radius = Math.Min(w, h) / 2 * 0.86;
        var inner = radius * 0.58;
        var maxLength = radius * 0.40;
        EnsurePens(p, Math.Max(3, radius * 0.05));

        dc.DrawEllipse(DiscBrush, new Pen(Frozen(new SolidColorBrush(Alpha(p.Primary, 0.15 + 0.5 * f.Light))), 1.5), c, inner * 0.9, inner * 0.9);

        for (var i = 0; i < RingBars; i++)
        {
            var angle = 2 * Math.PI * i / RingBars - Math.PI / 2;
            double length, opacity;
            var inward = false;
            switch (f.State)
            {
                case FaceState.Speaking:
                {
                    var shape = 0.35 + 0.65 * Math.Abs(Math.Sin(i * 0.83 + f.Ripple * 1.9) * Math.Cos(i * 0.31 - f.Ripple * 1.1));
                    length = 4 + maxLength * f.Light * shape;
                    opacity = 0.55 + 0.45 * f.Light;
                    break;
                }
                case FaceState.Listening:
                {
                    // Symmetric left and right: the bands run from the top (low) to the bottom (high).
                    var band = (int)(Math.Min(i, RingBars - i) / (RingBars / 2.0) * (_bands.Length - 1));
                    length = 4 + maxLength * 0.8 * _bands[band];
                    opacity = 0.55 + 0.45 * f.Light;
                    inward = true;
                    break;
                }
                case FaceState.Thinking:
                {
                    var d = Math.Abs(Math.IEEERemainder(angle - (f.Spin - Math.PI / 2), 2 * Math.PI));
                    var near = Math.Max(0, 1 - d / 0.9);
                    length = 4 + maxLength * 0.5 * near;
                    opacity = 0.25 + 0.75 * near;
                    break;
                }
                default:
                    length = 3 + 6 * f.Light;
                    opacity = 0.35 + 0.4 * f.Light;
                    break;
            }
            var dir = new Vector(Math.Cos(angle), Math.Sin(angle));
            var from = c + dir * inner;
            var to = c + dir * (inward ? Math.Max(inner * 0.25, inner - length) : inner + length);
            dc.PushOpacity(Math.Clamp(opacity, 0, 1));
            dc.DrawLine(_pens[i], from, to);
            dc.Pop();
        }
    }

    // ---- helpers ------------------------------------------------------------------------------------------------

    private static T Frozen<T>(T freezable) where T : System.Windows.Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static Color Alpha(Rgb c, double alpha) => Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), c.R, c.G, c.B);

    private static Rgb Dim(Rgb c, double factor) => new((byte)(c.R * factor), (byte)(c.G * factor), (byte)(c.B * factor));

    private static Rgb Mix(Rgb a, Rgb b, double t) => new(
        (byte)Math.Clamp(a.R + (b.R - a.R) * t, 0, 255), (byte)Math.Clamp(a.G + (b.G - a.G) * t, 0, 255), (byte)Math.Clamp(a.B + (b.B - a.B) * t, 0, 255));

    /// <summary>An arc of <paramref name="span"/> radians on a circle, starting at <paramref name="start"/> (0 at the top).</summary>
    private static Geometry Arc(Point centre, double radius, double start, double span)
    {
        Point At(double a) => new(centre.X + Math.Sin(a) * radius, centre.Y - Math.Cos(a) * radius);
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(At(start), false, false);
            ctx.ArcTo(At(start + span), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true, false);
        }
        g.Freeze();
        return g;
    }
}
