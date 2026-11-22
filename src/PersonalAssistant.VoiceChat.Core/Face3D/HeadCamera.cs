using System.Numerics;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

/// <summary>Frames a head: the camera looks straight at it along −Z (the head faces +Z), from the distance at which
/// a head of the given height fills <see cref="Fill"/> of the view height.</summary>
public static class HeadCamera
{
    public const float FieldOfViewDegrees = 25f;
    public const float Fill = 0.85f;

    /// <param name="center">The point at the centre of the view (the middle of the framed part).</param>
    /// <param name="height">The height to fit, in model units.</param>
    /// <param name="aspect">View width / height.</param>
    /// <param name="width">The width to fit as well (0: height only): the view backs off until both fit.</param>
    public static Camera Frame(Vector3 center, float height, float aspect, float fieldOfViewDegrees = FieldOfViewDegrees, float fill = Fill, float width = 0)
    {
        height = MathF.Max(height, width / Math.Max(0.01f, aspect));
        var fov = fieldOfViewDegrees * MathF.PI / 180f;
        var distance = height / (2 * fill * MathF.Tan(fov / 2));
        var eye = center + new Vector3(0, 0, distance);
        var view = Matrix4x4.CreateLookAt(eye, center, Vector3.UnitY);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(fov, Math.Max(0.01f, aspect), distance * 0.05f, distance * 4f);
        return new Camera(view, projection, eye);
    }
}
