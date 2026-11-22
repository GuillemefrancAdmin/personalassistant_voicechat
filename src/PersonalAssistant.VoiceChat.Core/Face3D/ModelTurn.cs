using System.Numerics;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

/// <summary>Turns the posed model as a whole about a centre point, after the rig and the poser (the user turns the head
/// with the mouse): first <c>yaw</c> about the vertical axis (positive: the face turns to the viewer's right), then
/// <c>pitch</c> about the horizontal axis (positive: the top of the head comes toward the viewer). The lights stay
/// where they are, as for a bust turned under lamps. The input batches are never changed: the turned positions and
/// normals go into buffers owned by this object, reused from frame to frame.</summary>
public sealed class ModelTurn
{
    public const float MaxPitchDegrees = 35f;

    private readonly List<(Vector3[] Positions, Vector3[]? Normals)> _buffers = [];
    private readonly List<RenderBatch> _out = [];

    public IReadOnlyList<RenderBatch> Apply(IReadOnlyList<RenderBatch> batches, Vector3 center, float yawDegrees, float pitchDegrees)
    {
        if (yawDegrees == 0 && pitchDegrees == 0) return batches;
        pitchDegrees = Math.Clamp(pitchDegrees, -MaxPitchDegrees, MaxPitchDegrees);
        var rotation = Matrix4x4.CreateRotationY(yawDegrees * MathF.PI / 180f) * Matrix4x4.CreateRotationX(pitchDegrees * MathF.PI / 180f);

        _out.Clear();
        for (var b = 0; b < batches.Count; b++)
        {
            var src = batches[b];
            if (_buffers.Count <= b) _buffers.Add((Array.Empty<Vector3>(), null));
            var (pos, nrm) = _buffers[b];
            if (pos.Length != src.Positions.Length) pos = new Vector3[src.Positions.Length];
            if (src.Normals is null) nrm = null;
            else if (nrm is null || nrm.Length != src.Normals.Length) nrm = new Vector3[src.Normals.Length];
            _buffers[b] = (pos, nrm);

            for (var i = 0; i < pos.Length; i++)
                pos[i] = Vector3.Transform(src.Positions[i] - center, rotation) + center;
            if (nrm is not null)
                for (var i = 0; i < nrm.Length; i++)
                    nrm[i] = Vector3.TransformNormal(src.Normals![i], rotation);
            _out.Add(src with { Positions = pos, Normals = nrm });
        }
        return _out;
    }
}
