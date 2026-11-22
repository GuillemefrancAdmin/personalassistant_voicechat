using System.Numerics;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

/// <summary>Poses a <see cref="FaceModel"/> on the CPU and returns its triangles in "face space" (the head faces +Z,
/// metres): morph targets blended (only those with a non-zero weight), then linear-blend skinning with the head, neck
/// and eye joints rotated by the pose; a model without skins turns rigidly around its head pivot. VRM 0.x models are
/// turned to face +Z. Buffers are reused between frames. Not thread-safe: one instance per render loop.</summary>
public sealed class Poser
{
    private const float NeckShare = 0.4f;
    private const float LookRange = 20f;

    private readonly FaceModel _model;
    private readonly int[] _order;
    private readonly Matrix4x4[] _world;
    private readonly float[][] _weights;
    private readonly Matrix4x4[][] _jointMatrices;
    private readonly List<(int Node, ModelPrimitive Prim, Vector3[] Pos, Vector3[] Nrm, RenderMaterial Mat)> _draws = new();
    private readonly List<RenderBatch> _batches = new();
    private readonly Matrix4x4 _root;
    private readonly bool _rigid;
    private Vector3 _pivot;

    private static readonly RenderMaterial DefaultMaterial = new() { BaseColor = new(0.8f, 0.8f, 0.8f, 1) };

    public Poser(FaceModel model)
    {
        _model = model;
        _world = new Matrix4x4[model.Nodes.Length];
        _order = TopologicalOrder(model.Nodes);
        _weights = model.Meshes.Select(m => new float[Math.Max(m.TargetNames.Length,
            m.Primitives.Length == 0 ? 0 : m.Primitives.Max(p => p.TargetPositions.Length))]).ToArray();
        _jointMatrices = model.Skins.Select(s => new Matrix4x4[s.Joints.Length]).ToArray();
        _root = model.FacesMinusZ ? Matrix4x4.CreateRotationY(MathF.PI) : Matrix4x4.Identity;
        _rigid = model.Skins.Length == 0;

        for (var i = 0; i < model.Nodes.Length; i++)
        {
            var node = model.Nodes[i];
            if (node.Mesh < 0 || node.Mesh >= model.Meshes.Length) continue;
            foreach (var p in model.Meshes[node.Mesh].Primitives)
            {
                var mat = p.Material >= 0 && p.Material < model.Materials.Length ? model.Materials[p.Material] : DefaultMaterial;
                _draws.Add((i, p, new Vector3[p.Positions.Length], new Vector3[p.Positions.Length], mat));
            }
        }

        // Rest pose: framing and pivot.
        Apply(new FacePose());
        float top = float.MinValue, minY = float.MaxValue;
        foreach (var d in _draws)
            foreach (var v in d.Pos)
            {
                top = MathF.Max(top, v.Y);
                minY = MathF.Min(minY, v.Y);
            }
        if (top == float.MinValue) { top = 1; minY = 0; }
        if (model.Neck >= 0)
        {
            // A bust: from the top of the head down to the upper chest, as far below the neck's base as 0.9 of the
            // neck-to-top height (about armpit height on a human), never below the model's lowest point.
            var neck = Vector3.Transform(Vector3.Zero, _world[model.Neck] * _root);
            var bottom = MathF.Max(minY, neck.Y - BustBelowNeck * MathF.Max(0.01f, top - neck.Y));
            FrameCenter = new Vector3(neck.X, (top + bottom) / 2, neck.Z);
            FrameHeight = top - bottom;
            // The head and hair must fit side to side; the arms and sleeves may leave the frame, as in a portrait.
            FrameWidth = 2 * HalfWidthAbove(neck.Y, neck.X);
            _pivot = model.Head >= 0 ? Vector3.Transform(Vector3.Zero, _world[model.Head] * _root) : neck;
        }
        else if (model.Head >= 0)
        {
            var head = Vector3.Transform(Vector3.Zero, _world[model.Head] * _root);
            var bottom = head.Y - 0.55f * MathF.Max(0.01f, top - head.Y);
            FrameCenter = new Vector3(head.X, (top + bottom) / 2, head.Z);
            FrameHeight = top - bottom;
            FrameWidth = 2 * HalfWidthAbove(bottom, head.X);
            _pivot = head;
        }
        else
        {
            var bottom = top - 0.25f * MathF.Max(0.01f, top - minY);
            var center = Centroid(bottom);
            FrameCenter = new Vector3(center.X, (top + bottom) / 2, center.Z);
            FrameHeight = top - bottom;
            FrameWidth = 2 * HalfWidthAbove(bottom, center.X);
            _pivot = new Vector3(center.X, bottom, center.Z);
        }
    }

    /// <summary>How far below the neck's base the bust framing goes, as a share of the neck-to-top height.</summary>
    public const float BustBelowNeck = 0.9f;

    /// <summary>The largest sideways distance from <paramref name="centerX"/> of a rest-pose vertex above <paramref name="bottom"/>.</summary>
    private float HalfWidthAbove(float bottom, float centerX)
    {
        var half = 0f;
        foreach (var d in _draws)
            foreach (var v in d.Pos)
                if (v.Y >= bottom) half = MathF.Max(half, MathF.Abs(v.X - centerX));
        return half;
    }

    /// <summary>The middle of the framed part (head to upper chest, or head and neck without a neck bone) in face space,
    /// for <see cref="HeadCamera.Frame"/>.</summary>
    public Vector3 FrameCenter { get; }

    /// <summary>The height of the framed part, for <see cref="HeadCamera.Frame"/>.</summary>
    public float FrameHeight { get; }

    /// <summary>The width of the framed part (shoulder to shoulder on a bust), for <see cref="HeadCamera.Frame"/>.</summary>
    public float FrameWidth { get; }

    /// <summary>The point the head turns around when the model has no skin.</summary>
    public Vector3 Pivot => _pivot;

    public IReadOnlyList<RenderBatch> Apply(FacePose pose)
    {
        SetWeights(pose);
        ComputeWorld(pose);
        for (var s = 0; s < _model.Skins.Length; s++)
        {
            var skin = _model.Skins[s];
            for (var j = 0; j < skin.Joints.Length; j++)
            {
                var node = skin.Joints[j];
                _jointMatrices[s][j] = node >= 0 && node < _world.Length ? skin.InverseBind[j] * _world[node] : Matrix4x4.Identity;
            }
        }

        var rigid = Matrix4x4.Identity;
        if (_rigid)
        {
            var q = FaceToModel(HeadRotation(pose));
            rigid = Matrix4x4.CreateTranslation(-_pivot) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(_pivot);
        }

        _batches.Clear();
        foreach (var (nodeIndex, prim, pos, nrm, mat) in _draws)
        {
            var node = _model.Nodes[nodeIndex];
            var weights = _weights[node.Mesh];
            var src = prim.Positions;
            var srcN = prim.Normals;
            Array.Copy(src, pos, src.Length);
            Array.Copy(srcN, nrm, Math.Min(srcN.Length, nrm.Length));
            for (var t = 0; t < prim.TargetPositions.Length && t < weights.Length; t++)
            {
                var w = weights[t];
                if (w == 0) continue;
                var dp = prim.TargetPositions[t];
                for (var i = 0; i < pos.Length && i < dp.Length; i++) pos[i] += dp[i] * w;
                if (prim.TargetNormals[t] is { } dn)
                    for (var i = 0; i < nrm.Length && i < dn.Length; i++) nrm[i] += dn[i] * w;
            }

            if (node.Skin >= 0 && node.Skin < _jointMatrices.Length && prim.Joints is { } joints && prim.Weights is { } jw)
            {
                var mats = _jointMatrices[node.Skin];
                for (var i = 0; i < pos.Length; i++)
                {
                    var wv = jw[i];
                    var m = Blend(mats, joints, i, wv);
                    m *= _root;
                    pos[i] = Vector3.Transform(pos[i], m);
                    nrm[i] = Vector3.TransformNormal(nrm[i], m);
                }
            }
            else
            {
                var m = _world[nodeIndex] * _root * rigid;
                for (var i = 0; i < pos.Length; i++)
                {
                    pos[i] = Vector3.Transform(pos[i], m);
                    nrm[i] = Vector3.TransformNormal(nrm[i], m);
                }
            }
            _batches.Add(new RenderBatch(pos, nrm, prim.Uvs, prim.Indices, mat));
        }
        return _batches;
    }

    private static Matrix4x4 Blend(Matrix4x4[] mats, int[] joints, int i, Vector4 w)
    {
        var sum = w.X + w.Y + w.Z + w.W;
        if (sum <= 0) return mats.Length > 0 ? mats[0] : Matrix4x4.Identity;
        var inv = 1 / sum;
        Matrix4x4 Get(int k) => (uint)joints[i * 4 + k] < (uint)mats.Length ? mats[joints[i * 4 + k]] : Matrix4x4.Identity;
        var m = Get(0) * (w.X * inv);
        if (w.Y > 0) m += Get(1) * (w.Y * inv);
        if (w.Z > 0) m += Get(2) * (w.Z * inv);
        if (w.W > 0) m += Get(3) * (w.W * inv);
        return m;
    }

    private void SetWeights(FacePose pose)
    {
        for (var m = 0; m < _weights.Length; m++)
        {
            var w = _weights[m];
            var defaults = _model.Meshes[m].DefaultWeights;
            for (var t = 0; t < w.Length; t++) w[t] = t < defaults.Length ? defaults[t] : 0;
        }
        Add(Expressions.Aa, pose.Aa);
        Add(Expressions.Ih, pose.Ih);
        Add(Expressions.Ou, pose.Ou);
        Add(Expressions.Ee, pose.Ee);
        Add(Expressions.Oh, pose.Oh);
        Add(Expressions.Fv, pose.Fv);
        Add(Expressions.Blink, pose.Blink);
        if (!_model.HasEyeBones)
        {
            Add(pose.GazeYaw > 0 ? Expressions.LookLeft : Expressions.LookRight, MathF.Abs(pose.GazeYaw) / LookRange);
            Add(pose.GazePitch > 0 ? Expressions.LookUp : Expressions.LookDown, MathF.Abs(pose.GazePitch) / LookRange);
        }
    }

    private void Add(string expression, float weight)
    {
        if (weight <= 0.001f || !_model.Expressions.TryGetValue(expression, out var binds)) return;
        weight = MathF.Min(1, weight);
        foreach (var b in binds)
        {
            if ((uint)b.Mesh >= (uint)_weights.Length) continue;
            var w = _weights[b.Mesh];
            if ((uint)b.Target >= (uint)w.Length) continue;
            w[b.Target] = MathF.Min(1, w[b.Target] + weight * b.Weight);
        }
    }

    private static Quaternion HeadRotation(FacePose p) => Quaternion.CreateFromYawPitchRoll(
        p.HeadYaw * MathF.PI / 180, -p.HeadPitch * MathF.PI / 180, -p.HeadRoll * MathF.PI / 180);

    /// <summary>A rotation given in face space (facing +Z) expressed in model space.</summary>
    private Quaternion FaceToModel(Quaternion q) => _model.FacesMinusZ ? new Quaternion(-q.X, q.Y, -q.Z, q.W) : q;

    private void ComputeWorld(FacePose pose)
    {
        var nodes = _model.Nodes;
        Quaternion? head = null, neck = null, eyes = null;
        if (!_rigid)
        {
            var full = FaceToModel(HeadRotation(pose));
            if (_model.Neck >= 0 && _model.Head >= 0)
            {
                neck = Quaternion.Slerp(Quaternion.Identity, full, NeckShare);
                head = Quaternion.Slerp(Quaternion.Identity, full, 1 - NeckShare);
            }
            else if (_model.Head >= 0) head = full;
            else if (_model.Neck >= 0) neck = full;
        }
        if (_model.HasEyeBones)
            eyes = FaceToModel(Quaternion.CreateFromYawPitchRoll(pose.GazeYaw * MathF.PI / 180, -pose.GazePitch * MathF.PI / 180, 0));

        foreach (var i in _order)
        {
            var n = nodes[i];
            var w = n.Parent >= 0 ? n.Local * _world[n.Parent] : n.Local;
            Quaternion? extra = i == _model.Head ? head : i == _model.Neck ? neck
                : i == _model.LeftEye || i == _model.RightEye ? eyes : null;
            if (extra is { } q && q != Quaternion.Identity)
            {
                var o = w.Translation;
                w = w * Matrix4x4.CreateTranslation(-o) * Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(o);
            }
            _world[i] = w;
        }
    }

    private Vector3 Centroid(float minY)
    {
        Vector3 sum = Vector3.Zero;
        var n = 0;
        foreach (var d in _draws)
            foreach (var v in d.Pos)
                if (v.Y >= minY) { sum += v; n++; }
        return n > 0 ? sum / n : Vector3.Zero;
    }

    private static int[] TopologicalOrder(ModelNode[] nodes)
    {
        var order = new List<int>(nodes.Length);
        var state = new byte[nodes.Length];
        void Visit(int i)
        {
            if (state[i] != 0) return;
            state[i] = 1;
            var p = nodes[i].Parent;
            if (p >= 0 && p < nodes.Length && state[p] == 0) Visit(p);
            state[i] = 2;
            order.Add(i);
        }
        for (var i = 0; i < nodes.Length; i++) Visit(i);
        return order.ToArray();
    }
}
