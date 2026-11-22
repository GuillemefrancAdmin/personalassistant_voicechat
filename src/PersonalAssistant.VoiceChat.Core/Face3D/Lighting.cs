using System.Numerics;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

/// <summary>Per-pixel shading for the head: a wrap-lit key light, a soft fill from the other side, a small Blinn
/// specular, a rim light whose colour shows the face's state, and a slight warm tint where the key light turns into
/// shadow (skin). All colours are linear. Directions point towards the light, in world space (the head faces +Z,
/// towards the camera).</summary>
public sealed class Lighting
{
    public Vector3 KeyDirection { get; init; } = Vector3.Normalize(new Vector3(-0.55f, 0.55f, 0.65f));
    public Vector3 KeyColor { get; init; } = new(1.05f, 1.0f, 0.95f);
    public float Wrap { get; init; } = 0.35f;
    public Vector3 FillDirection { get; init; } = Vector3.Normalize(new Vector3(0.7f, 0.1f, 0.6f));
    public Vector3 FillColor { get; init; } = new(0.28f, 0.30f, 0.36f);
    public Vector3 Ambient { get; init; } = new(0.10f, 0.10f, 0.12f);
    public float Specular { get; init; } = 0.12f;
    public float Shininess { get; init; } = 28f;
    public Vector3 TerminatorTint { get; init; } = new(0.20f, 0.06f, 0.03f);

    /// <summary>Colour of the rim light (the state colour); its strength is <see cref="RimStrength"/>.</summary>
    public Vector3 RimColor { get; set; } = new(1f, 0.45f, 0.15f);
    public float RimStrength { get; set; } = 0.9f;

    /// <summary>The lit colour of a surface point.</summary>
    /// <param name="albedo">Linear base colour.</param>
    /// <param name="normal">Unit surface normal (towards the viewer for double-sided back faces).</param>
    /// <param name="toEye">Unit vector from the point to the camera.</param>
    public Vector3 Shade(Vector3 albedo, Vector3 normal, Vector3 toEye)
    {
        var nl = Vector3.Dot(normal, KeyDirection);
        var key = MathF.Max(0, (nl + Wrap) / (1 + Wrap));
        var fill = MathF.Max(0, Vector3.Dot(normal, FillDirection));

        // Warm band where the key light falls off (subsurface look on skin).
        var t = 1 - MathF.Min(1, MathF.Abs(nl + 0.1f) * 3.3f);
        var terminator = t > 0 ? TerminatorTint * (t * t) : Vector3.Zero;

        var diffuse = albedo * (Ambient + KeyColor * key + FillColor * fill) + albedo * terminator;

        var h = Vector3.Normalize(KeyDirection + toEye);
        var nh = MathF.Max(0, Vector3.Dot(normal, h));
        var spec = nl > 0 ? Specular * MathF.Pow(nh, Shininess) : 0;

        var nv = MathF.Max(0, Vector3.Dot(normal, toEye));
        var rimT = 1 - nv;
        var rim = RimColor * (RimStrength * rimT * rimT * rimT);

        return diffuse + new Vector3(spec) + rim;
    }
}
