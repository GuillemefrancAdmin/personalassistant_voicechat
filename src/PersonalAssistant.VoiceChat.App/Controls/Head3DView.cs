using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PersonalAssistant.VoiceChat.App.Audio;
using PersonalAssistant.VoiceChat.Core.Face;
using PersonalAssistant.VoiceChat.Core.Face3D;

namespace PersonalAssistant.VoiceChat.App.Controls;

/// <summary>The assistant's 3D head, rendered on the CPU by Core's software rasteriser on a background thread at
/// 30 frames per second, and shown as a bitmap. Each frame reads the mouth shape one frame ahead of the heard clock
/// (the frame is on screen about one frame after it is rendered), picks the state with <see cref="FaceStates.Choose"/>,
/// poses the model with <see cref="FaceRig"/> and <see cref="Poser"/>, and renders it. The loop runs only while the
/// view is loaded, visible and the window is not minimised. With Windows animations off there is no blink, sway or
/// drift. 2×2 supersampling is used while frames take under 12 ms, and dropped above 25 ms.
/// The user turns the head by dragging it with the mouse (left/right: all the way round; up/down: tilt, ±35°) or with
/// the arrow keys; a double-click or Home brings it back facing the user.</summary>
public sealed class Head3DView : FrameworkElement
{
    public static readonly DependencyProperty PlaybackProperty = DependencyProperty.Register(
        nameof(Playback), typeof(PlaybackEngine), typeof(Head3DView), new PropertyMetadata(null, (d, e) => ((Head3DView)d)._playback = (PlaybackEngine?)e.NewValue));
    public static readonly DependencyProperty IsRecordingProperty = DependencyProperty.Register(
        nameof(IsRecording), typeof(bool), typeof(Head3DView), new PropertyMetadata(false, (d, e) => ((Head3DView)d)._recording = (bool)e.NewValue));
    public static readonly DependencyProperty IsSpeechDetectedProperty = DependencyProperty.Register(
        nameof(IsSpeechDetected), typeof(bool), typeof(Head3DView), new PropertyMetadata(false, (d, e) => ((Head3DView)d)._speech = (bool)e.NewValue));
    public static readonly DependencyProperty IsProcessingProperty = DependencyProperty.Register(
        nameof(IsProcessing), typeof(bool), typeof(Head3DView), new PropertyMetadata(false, (d, e) => ((Head3DView)d)._processing = (bool)e.NewValue));
    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model), typeof(FaceModel), typeof(Head3DView), new PropertyMetadata(null, (d, e) => ((Head3DView)d)._model = (FaceModel?)e.NewValue));
    /// <summary>The turn the head eases toward (degrees): set by the mouse and keys, or bound to the view model (an agent's turn_head).</summary>
    public static readonly DependencyProperty TurnYawProperty = DependencyProperty.Register(
        nameof(TurnYaw), typeof(double), typeof(Head3DView),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((Head3DView)d)._targetYaw = (float)(double)e.NewValue));
    public static readonly DependencyProperty TurnPitchProperty = DependencyProperty.Register(
        nameof(TurnPitch), typeof(double), typeof(Head3DView),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, e) => ((Head3DView)d)._targetPitch = (float)(double)e.NewValue,
            (_, v) => Math.Clamp((double)v, -ModelTurn.MaxPitchDegrees, ModelTurn.MaxPitchDegrees)));

    private const double FramePeriod = 1.0 / 30;
    private const int MaxRenderThreads = 3;
    /// <summary>Supersampling renders 4× the pixels: only while that stays under this many (a small card), so a large
    /// card keeps the head within one logical processor.</summary>
    private const int MaxSupersamplePixels = 700_000;
    private const double StatsWindowS = 30;

    // State colours of the rim light (sRGB), like the 2D outline.
    private static readonly Vector3 Blue = Linear(56, 189, 248);
    private static readonly Vector3 Amber = Linear(251, 191, 36);
    private static readonly Vector3 Orange = Linear(251, 146, 60);

    // Inputs written by the UI thread, read by the render thread.
    private volatile PlaybackEngine? _playback;
    private volatile bool _recording, _speech, _processing, _active, _animations = true;
    private volatile FaceModel? _model;
    private volatile int _pixelWidth, _pixelHeight;

    // Turn chosen with the mouse or the keyboard (degrees), eased toward on the render thread.
    private const float DegreesPerPixel = 0.5f, KeyStep = 15f, TurnTau = 0.06f;
    private volatile float _targetYaw, _targetPitch;
    private Point? _dragFrom;
    private double _dragYaw, _dragPitch;

    private readonly AutoResetEvent _wake = new(false);
    private readonly object _frameLock = new();
    private Thread? _thread;
    private volatile bool _closed;
    private Window? _window;

    // Frame hand-off: the render thread fills _back, swaps it with _ready; the UI copies _ready into the bitmap.
    private FrameBuffer _back = new(1, 1), _ready = new(1, 1);
    private bool _frameWaiting, _copyQueued;
    private WriteableBitmap? _bitmap;

    public Head3DView()
    {
        Focusable = true;
        Cursor = Cursors.Hand;
        ToolTip = "Fais glisser pour tourner la tête (ou les flèches) · double-clic pour la remettre de face";
        System.Windows.Automation.AutomationProperties.SetName(this, "Tête de l'assistant");
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is not null)
            {
                _window.StateChanged += OnWindowStateChanged;
                _window.Closed += OnWindowClosed;
            }
            UpdateActive();
        };
        Unloaded += (_, _) =>
        {
            if (_window is not null)
            {
                _window.StateChanged -= OnWindowStateChanged;
                _window.Closed -= OnWindowClosed;
            }
            _window = null;
            UpdateActive();
        };
        IsVisibleChanged += (_, _) => UpdateActive();
        SizeChanged += (_, _) => UpdatePixelSize();
    }

    public PlaybackEngine? Playback { get => (PlaybackEngine?)GetValue(PlaybackProperty); set => SetValue(PlaybackProperty, value); }
    public bool IsRecording { get => (bool)GetValue(IsRecordingProperty); set => SetValue(IsRecordingProperty, value); }
    public bool IsSpeechDetected { get => (bool)GetValue(IsSpeechDetectedProperty); set => SetValue(IsSpeechDetectedProperty, value); }
    public bool IsProcessing { get => (bool)GetValue(IsProcessingProperty); set => SetValue(IsProcessingProperty, value); }
    public FaceModel? Model { get => (FaceModel?)GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public double TurnYaw { get => (double)GetValue(TurnYawProperty); set => SetValue(TurnYawProperty, value); }
    public double TurnPitch { get => (double)GetValue(TurnPitchProperty); set => SetValue(TurnPitchProperty, value); }

    /// <summary>A turn chosen in the view: kept by the bindings, so the view model (and get_state) sees it.</summary>
    private void SetTurn(double yaw, double pitch)
    {
        SetCurrentValue(TurnYawProperty, yaw);
        SetCurrentValue(TurnPitchProperty, Math.Clamp(pitch, -ModelTurn.MaxPitchDegrees, ModelTurn.MaxPitchDegrees));
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new HeadPeer(this);

    /// <summary>Makes the head visible to screen readers and UI automation (an image that takes keyboard focus).</summary>
    private sealed class HeadPeer(Head3DView owner) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
    {
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
            System.Windows.Automation.Peers.AutomationControlType.Image;
        protected override string GetClassNameCore() => nameof(Head3DView);
        protected override bool IsContentElementCore() => true;
        protected override bool IsControlElementCore() => true;
    }

    // ---- Turning the head ----------------------------------------------------------------------

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        e.Handled = true;
        if (e.ClickCount == 2)
        {
            ResetTurn();
            return;
        }
        _dragFrom = e.GetPosition(this);
        (_dragYaw, _dragPitch) = (TurnYaw, TurnPitch);
        CaptureMouse();
        Cursor = Cursors.SizeAll;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragFrom is not { } from || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        SetTurn(_dragYaw + (p.X - from.X) * DegreesPerPixel, _dragPitch + (p.Y - from.Y) * DegreesPerPixel);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        EndDrag();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndDrag();
    }

    private void EndDrag()
    {
        if (_dragFrom is null) return;
        _dragFrom = null;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Cursor = Cursors.Hand;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.Key)
        {
            case Key.Left: SetTurn(TurnYaw - KeyStep, TurnPitch); break;
            case Key.Right: SetTurn(TurnYaw + KeyStep, TurnPitch); break;
            case Key.Up: SetTurn(TurnYaw, TurnPitch - KeyStep); break;
            case Key.Down: SetTurn(TurnYaw, TurnPitch + KeyStep); break;
            case Key.Home: ResetTurn(); break;
            default: return;
        }
        e.Handled = true;
    }

    /// <summary>Back to facing the user, by the shortest way (not unwinding several full turns).</summary>
    private void ResetTurn()
    {
        SetTurn(Math.Round(TurnYaw / 360) * 360, 0);
    }

    private static Vector3 Linear(byte r, byte g, byte b) =>
        new(ColorSpace.ToLinear(r / 255f), ColorSpace.ToLinear(g / 255f), ColorSpace.ToLinear(b / 255f));

    private void OnWindowStateChanged(object? sender, EventArgs e) => UpdateActive();

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _active = false;
        _wake.Set();
    }

    private void UpdatePixelSize()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        _pixelWidth = Math.Max(1, (int)Math.Round(ActualWidth * dpi.DpiScaleX));
        _pixelHeight = Math.Max(1, (int)Math.Round(ActualHeight * dpi.DpiScaleY));
    }

    /// <summary>Render only while loaded, visible and not minimised.</summary>
    private void UpdateActive()
    {
        var want = !_closed && IsLoaded && IsVisible && _window is { WindowState: not WindowState.Minimized };
        _animations = SystemParameters.ClientAreaAnimation;
        if (want == _active) return;
        _active = want;
        if (want)
        {
            UpdatePixelSize();
            _thread ??= StartThread();
            _wake.Set();
        }
    }

    private Thread StartThread()
    {
        var t = new Thread(RenderLoop) { IsBackground = true, Name = "Head3DView render", Priority = ThreadPriority.BelowNormal };
        t.Start();
        return t;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_bitmap is not null)
            dc.DrawImage(_bitmap, new Rect(0, 0, ActualWidth, ActualHeight));
    }

    /// <summary>On the UI thread: copies the latest frame into the bitmap.</summary>
    private void CopyFrame()
    {
        lock (_frameLock)
        {
            _copyQueued = false;
            if (!_frameWaiting) return;
            _frameWaiting = false;
            var f = _ready;
            if (_bitmap is null || _bitmap.PixelWidth != f.Width || _bitmap.PixelHeight != f.Height)
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                _bitmap = new WriteableBitmap(f.Width, f.Height, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null);
                InvalidateVisual();
            }
            _bitmap.WritePixels(new Int32Rect(0, 0, f.Width, f.Height), f.Color, f.Width * 4, 0);
        }
    }

    private void RenderLoop()
    {
        // Three bands at most: a frame of the bust takes about 4.5 ms that way, well inside the 33 ms frame period,
        // for a third of the CPU that all cores spend (the bands' overhead grows faster than the time saved).
        var rasterizer = new Rasterizer();
        rasterizer.Threads = Math.Min(rasterizer.Threads, MaxRenderThreads);
        var lighting = new Lighting();
        var turn = new ModelTurn();
        float yaw = 0, pitch = 0;
        var rig = new FaceRig(Environment.TickCount);
        var hi = new FrameBuffer(1, 1);
        Poser? poser = null;
        FaceModel? posed = null;
        var clock = Stopwatch.StartNew();
        var supersample = false;
        var running = false;
        double frameAvg = 0, frameCount = 0, windowStart = 0;
        double speakFrames = 0, speakWall = 0, speakRenderMs = 0, lastStart = 0;
        using var timer = new FrameTimer();

        while (!_closed)
        {
            if (!_active)
            {
                if (running) Trace.WriteLine("[face3d] render loop stopped");
                running = false;
                _wake.WaitOne();
                continue;
            }
            if (!running)
            {
                Trace.WriteLine("[face3d] render loop started");
                running = true;
                lastStart = clock.Elapsed.TotalSeconds;
                speakFrames = speakWall = speakRenderMs = 0;
            }

            var start = clock.Elapsed.TotalSeconds;
            var sinceLast = start - lastStart;
            lastStart = start;
            try
            {
                var model = _model;
                if (!ReferenceEquals(model, posed))
                {
                    posed = model;
                    poser = model is null ? null : new Poser(model);
                    if (model is not null)
                    {
                        rig.HasFv = model.Has(Expressions.Fv);
                        rig.CanBlink = model.Has(Expressions.Blink);
                    }
                }
                if (poser is not null)
                {
                    var playback = _playback;
                    var heard = MouthSnapshot.Silent;
                    if (playback is not null)
                    {
                        var ahead = (long)(FramePeriod * playback.SampleRate);
                        heard = playback.MouthTrack.Read(playback.HeardClock + ahead, playback.SampleRate);
                    }
                    var state = FaceStates.Choose(heard, _recording, _speech, _processing);
                    rig.Animations = _animations;
                    var pose = rig.Update(start, heard, state);
                    lighting.RimColor = state switch
                    {
                        FaceState.Listening => Blue,
                        FaceState.Thinking => Amber,
                        _ => Orange,
                    };
                    lighting.RimStrength = state == FaceState.Idle ? 0.45f : 0.8f;

                    int w = _pixelWidth, h = _pixelHeight;
                    var ss = supersample ? 2 : 1;
                    var target = ss == 1 ? _back : hi;
                    _back.Resize(w, h);
                    target.Resize(w * ss, h * ss);
                    target.Clear();
                    var camera = HeadCamera.Frame(poser.FrameCenter, poser.FrameHeight, (float)w / h, width: poser.FrameWidth);
                    var ease = 1f - MathF.Exp(-(float)Math.Min(sinceLast, 0.25) / TurnTau);
                    yaw += (_targetYaw - yaw) * ease;
                    pitch += (_targetPitch - pitch) * ease;
                    if (MathF.Abs(_targetYaw - yaw) < 0.05f) yaw = _targetYaw;
                    if (MathF.Abs(_targetPitch - pitch) < 0.05f) pitch = _targetPitch;
                    FaceRig.LookAtViewer(pose, yaw, pitch);
                    rasterizer.Render(target, turn.Apply(poser.Apply(pose), poser.FrameCenter, yaw, pitch), camera, lighting);
                    if (ss == 2) hi.DownsampleInto(_back);

                    lock (_frameLock)
                    {
                        (_back, _ready) = (_ready, _back);
                        _frameWaiting = true;
                        if (!_copyQueued)
                        {
                            _copyQueued = true;
                            Dispatcher.BeginInvoke(DispatcherPriority.Render, CopyFrame);
                        }
                    }

                    var ms = (clock.Elapsed.TotalSeconds - start) * 1000;
                    frameAvg += ms;
                    frameCount++;
                    if (state == FaceState.Speaking)
                    {
                        speakFrames++;
                        speakWall += sinceLast;
                        speakRenderMs += ms;
                    }
                }
            }
            catch (Exception e)
            {
                Trace.WriteLine($"[face3d] frame failed: {e.Message}");
            }

            var now = clock.Elapsed.TotalSeconds;
            if (now - windowStart >= 1)
            {
                // Adaptive quality from the last second's average frame time.
                var avg = frameCount > 0 ? frameAvg / frameCount : 0;
                var fits = 4L * _pixelWidth * _pixelHeight <= MaxSupersamplePixels;
                if (!supersample && frameCount > 0 && avg < 12 && fits) supersample = true;
                else if (supersample && (avg > 25 || !fits)) supersample = false;
                frameAvg = frameCount = 0;
                windowStart = now;
            }
            if (speakWall >= StatsWindowS)
            {
                Trace.WriteLine($"[face3d] while speaking: {speakFrames / speakWall:F1} fps over {speakWall:F0} s, "
                                + $"{speakRenderMs / speakFrames:F1} ms per frame, supersampling {(supersample ? "2×" : "off")}, "
                                + $"{_pixelWidth}×{_pixelHeight} px, {rasterizer.LastTriangleCount} triangles");
                speakFrames = speakWall = speakRenderMs = 0;
            }

            var wait = FramePeriod - (clock.Elapsed.TotalSeconds - start);
            if (wait > 0) timer.Wait(wait);
        }
    }

    /// <summary>A high-resolution waitable timer, so the loop keeps 30 Hz instead of the 15.6 ms default tick.</summary>
    private sealed class FrameTimer : IDisposable
    {
        private const uint CreateWaitableTimerHighResolution = 0x2;
        private const uint TimerAllAccess = 0x1F0003;
        private readonly IntPtr _handle = CreateWaitableTimerExW(IntPtr.Zero, null, CreateWaitableTimerHighResolution, TimerAllAccess);

        public void Wait(double seconds)
        {
            if (_handle == IntPtr.Zero)
            {
                Thread.Sleep(TimeSpan.FromSeconds(seconds));
                return;
            }
            var due = -(long)(seconds * 10_000_000); // relative, 100 ns units
            if (SetWaitableTimer(_handle, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                WaitForSingleObject(_handle, 1000);
        }

        public void Dispose()
        {
            if (_handle != IntPtr.Zero) CloseHandle(_handle);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWaitableTimerExW(IntPtr attributes, string? name, uint flags, uint access);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int period, IntPtr completion, IntPtr arg, bool resume);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
