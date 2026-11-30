namespace PersonalAssistant.VoiceChat.Core.Face;

/// <summary>What a frame of Œil, Orbe or Anneau shows. <see cref="Light"/> is the smoothed brightness (0 to 1);
/// <see cref="Scale"/> swells with it; <see cref="Ripple"/> is the phase of the surface's movement (radians);
/// <see cref="Spin"/> is how far the thinking arc or swirl has turned (radians); <see cref="Think"/> (0 to 1) fades in
/// while the assistant is thinking, for the colour change.</summary>
public readonly record struct DisplayFrame(FaceState State, double Light, double Scale, double Ripple, double Spin, double Think);

/// <summary>Turns the state and the loudness being heard into the light, size and movement of the voice display. The
/// light rises fast and falls slower, so words read as pulses without flicker. With animations off nothing moves on its
/// own (no breathing, ripple or spin); the light still follows the voice and the microphone, and the state shows by
/// colour. One instance per view, called from the render loop.</summary>
public sealed class VoiceDisplayMotion
{
    public const double RiseSeconds = 0.04;
    public const double FallSeconds = 0.18;
    public const double ThinkFadeSeconds = 0.3;
    public const double BreathSeconds = 4;
    /// <summary>How fast the thinking arc turns, in radians per second.</summary>
    public const double SpinPerSecond = 2.2;

    private double _light, _ripple, _spin, _think;
    private double? _last;

    /// <summary>The frame at <paramref name="now"/> (seconds, any steady clock). <paramref name="level"/> is the loudness
    /// being heard, or the microphone's while listening (0 to 1).</summary>
    public DisplayFrame Update(FaceState state, double level, double now, bool animations)
    {
        level = Math.Clamp(double.IsNaN(level) ? 0 : level, 0, 1);
        var dt = _last is { } last ? Math.Clamp(now - last, 0, 0.25) : 0;
        var first = _last is null;
        _last = now;

        double target;
        switch (state)
        {
            case FaceState.Speaking:
            case FaceState.Listening:
                target = 0.2 + 0.8 * level;
                break;
            case FaceState.Thinking:
                target = 0.4 + (animations ? 0.1 * Math.Sin(now * 3) : 0);
                break;
            default:
                target = animations ? 0.16 + 0.07 * (0.5 + 0.5 * Math.Sin(2 * Math.PI * now / BreathSeconds)) : 0.18;
                break;
        }

        if (first) _light = target;
        else
        {
            var tau = target > _light ? RiseSeconds : FallSeconds;
            _light += (target - _light) * (1 - Math.Exp(-dt / tau));
        }

        var thinkTarget = state == FaceState.Thinking ? 1.0 : 0.0;
        _think = first ? thinkTarget : _think + (thinkTarget - _think) * (1 - Math.Exp(-dt / ThinkFadeSeconds));

        if (animations)
        {
            _ripple += dt * (0.7 + 2.0 * _light);
            if (state == FaceState.Thinking) _spin += dt * SpinPerSecond;
        }

        return new DisplayFrame(state, _light, 1 + 0.12 * _light, _ripple, _spin, _think);
    }
}
