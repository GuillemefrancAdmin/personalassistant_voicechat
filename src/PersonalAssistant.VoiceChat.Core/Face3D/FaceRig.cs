using PersonalAssistant.VoiceChat.Core.Face;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

/// <summary>What the 3D face should look like at one frame: expression weights (0–1), gaze and head rotation in
/// degrees, in the head's own frame (it faces +Z; positive yaw turns towards the head's left, i.e. the viewer's
/// right; positive pitch looks up; positive roll tilts the top of the head towards the head's left).</summary>
public sealed class FacePose
{
    public float Aa, Ih, Ou, Ee, Oh, Fv, Blink;
    public float GazeYaw, GazePitch;
    public float HeadYaw, HeadPitch, HeadRoll;

    public float Mouth(string expression) => expression switch
    {
        Expressions.Aa => Aa, Expressions.Ih => Ih, Expressions.Ou => Ou, Expressions.Ee => Ee, Expressions.Oh => Oh,
        Expressions.Fv => Fv, _ => 0,
    };

    public void CopyTo(FacePose other)
    {
        other.Aa = Aa; other.Ih = Ih; other.Ou = Ou; other.Ee = Ee; other.Oh = Oh; other.Fv = Fv; other.Blink = Blink;
        other.GazeYaw = GazeYaw; other.GazePitch = GazePitch;
        other.HeadYaw = HeadYaw; other.HeadPitch = HeadPitch; other.HeadRoll = HeadRoll;
    }
}

/// <summary>Turns the heard mouth shape and the face's state into a <see cref="FacePose"/>, frame by frame: the
/// mouth shape drives one expression (A→aa, E→ee, I→ih, O→oh, U→ou, F/V→fv when the model has it, else a light ih),
/// scaled by openness and eased like the 2D mouth; the eyes blink every 3–6 s; the state sets the gaze and head
/// (idle: slow breathing sway and drifting eyes; listening: facing the camera with a slight tilt; thinking: eyes up
/// and aside; speaking: small nods with the voice). With animations off (Windows reduced motion) there is no blink,
/// sway or drift, but the state poses still apply. Not thread-safe: one instance per render loop.</summary>
public sealed class FaceRig
{
    /// <summary>Easing time constant of the mouth (≈ 45 ms in the design; 40 ms keeps a closed mouth under 0.1
    /// within 0.1 s).</summary>
    public const double MouthTau = 0.040;
    public const double PoseTau = 0.25;
    public const double BlinkDuration = 0.16;
    public const float FvLightIh = 0.3f;
    public const float FvWeight = 0.8f;
    /// <summary>How far the eyes turn in the head to keep looking at the viewer (beyond, they stay at the limit).</summary>
    public const float MaxEyeYaw = 35f, MaxEyePitch = 25f;
    /// <summary>Thinking: the head turns and tilts a little (the eyes stay on the viewer).</summary>
    public const float ThinkingHeadYaw = 5f, ThinkingHeadPitch = 4f, ThinkingHeadRoll = -3f;
    public const float ListeningRoll = 4f;

    private readonly Random _random;
    private readonly FacePose _pose = new();
    private double _nextBlink;
    private double _blinkStart = double.NegativeInfinity;
    private double _lastTime = double.NaN;

    public FaceRig(int seed = 1)
    {
        _random = new Random(seed);
        _nextBlink = 2 + _random.NextDouble() * 2;
    }

    /// <summary>The model has an <c>fv</c> expression (the built-in head); otherwise F/V is a light ih.</summary>
    public bool HasFv { get; set; }

    /// <summary>The model can blink (a missing blink expression only turns blinking off).</summary>
    public bool CanBlink { get; set; } = true;

    /// <summary>False when Windows asks for fewer animations.</summary>
    public bool Animations { get; set; } = true;

    public FacePose Pose => _pose;

    /// <summary>Advances to <paramref name="time"/> (seconds, any origin, increasing) and returns the pose.</summary>
    public FacePose Update(double time, MouthSnapshot mouth, FaceState state)
    {
        var dt = double.IsNaN(_lastTime) ? 1.0 : Math.Clamp(time - _lastTime, 0, 1.0);
        _lastTime = time;
        var mouthK = (float)(1 - Math.Exp(-dt / MouthTau));
        var poseK = (float)(1 - Math.Exp(-dt / PoseTau));

        // Mouth: only while the assistant is heard; a replayed question keeps the lips still.
        float aa = 0, ih = 0, ou = 0, ee = 0, oh = 0, fv = 0;
        if (!mouth.UserAudio)
        {
            var open = Math.Clamp(mouth.Openness * 1.1f, 0, 1);
            switch (mouth.Shape)
            {
                case Viseme.A: aa = open; break;
                case Viseme.E: ee = open; break;
                case Viseme.I: ih = open; break;
                case Viseme.O: oh = open; break;
                case Viseme.U: ou = open; break;
                case Viseme.FV:
                    if (HasFv) fv = FvWeight;
                    else ih = FvLightIh;
                    break;
            }
        }
        _pose.Aa += (aa - _pose.Aa) * mouthK;
        _pose.Ih += (ih - _pose.Ih) * mouthK;
        _pose.Ou += (ou - _pose.Ou) * mouthK;
        _pose.Ee += (ee - _pose.Ee) * mouthK;
        _pose.Oh += (oh - _pose.Oh) * mouthK;
        _pose.Fv += (fv - _pose.Fv) * mouthK;

        // Blink: a 160 ms close-and-open every 3–6 s.
        if (Animations && CanBlink)
        {
            if (time >= _nextBlink)
            {
                _blinkStart = time;
                _nextBlink = time + 3 + _random.NextDouble() * 3;
            }
            var b = (time - _blinkStart) / BlinkDuration;
            _pose.Blink = b is >= 0 and < 1 ? (float)(1 - Math.Abs(b * 2 - 1)) : 0;
        }
        else
        {
            _pose.Blink = 0;
            _blinkStart = double.NegativeInfinity;
        }

        // Head by state; the eyes always look at the viewer (below).
        float headYaw = 0, headPitch = 0, headRoll = 0;
        var t = (float)time;
        switch (state)
        {
            case FaceState.Idle:
                if (Animations)
                {
                    headPitch = 2f * MathF.Sin(2 * MathF.PI * t / 4.5f);
                    headYaw = 3f * MathF.Sin(2 * MathF.PI * t / 11f);
                }
                break;
            case FaceState.Listening:
                headRoll = ListeningRoll;
                break;
            case FaceState.Thinking:
                headYaw = ThinkingHeadYaw;
                headPitch = ThinkingHeadPitch;
                headRoll = ThinkingHeadRoll;
                break;
            case FaceState.Speaking:
                var open = _pose.Aa + _pose.Oh + _pose.Ou + 0.6f * (_pose.Ee + _pose.Ih);
                headPitch = -3f * Math.Clamp(open, 0, 1);
                if (Animations) headYaw = 1.5f * MathF.Sin(2 * MathF.PI * t / 5f);
                break;
        }
        _pose.HeadYaw += (headYaw - _pose.HeadYaw) * poseK;
        _pose.HeadPitch += (headPitch - _pose.HeadPitch) * poseK;
        _pose.HeadRoll += (headRoll - _pose.HeadRoll) * poseK;
        LookAtViewer(_pose, 0, 0);
        return _pose;
    }

    /// <summary>Points the eyes at the viewer: they cancel the head's own yaw and pitch and the turn the user gave the
    /// whole head with the mouse (<see cref="ModelTurn"/>: yaw, then pitch, in degrees), as far as
    /// <see cref="MaxEyeYaw"/> / <see cref="MaxEyePitch"/> allow.</summary>
    public static void LookAtViewer(FacePose pose, float turnYaw, float turnPitch)
    {
        turnYaw -= MathF.Round(turnYaw / 360f) * 360f;   // 350° is 10° the other way
        pose.GazeYaw = Math.Clamp(-(pose.HeadYaw + turnYaw), -MaxEyeYaw, MaxEyeYaw);
        // Positive head pitch looks up; positive turn pitch brings the top of the head forward (looking down).
        pose.GazePitch = Math.Clamp(turnPitch - pose.HeadPitch, -MaxEyePitch, MaxEyePitch);
    }
}
