using System.Numerics;
using System.Runtime.CompilerServices;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

/// <summary>A software triangle rasteriser: perspective projection, near-plane clipping, back-face culling,
/// edge functions with the top-left fill rule, a depth buffer, perspective-correct interpolation of position,
/// normal and UV, bilinear texturing, alpha cut-out in the opaque pass and a back-to-front blended pass without
/// depth writes. The image is split into horizontal bands rendered in parallel; every pixel sees the triangles in the
/// same order whatever the thread count, so the result does not depend on it. Not thread-safe: one instance per
/// render thread (it keeps its work buffers between frames).</summary>
public sealed class Rasterizer
{
    private const float AlphaEpsilon = 1f / 255f;

    private struct ClipVertex
    {
        public Vector4 C;
        public Vector3 P, N;
        public Vector2 Uv;
    }

    private struct ScreenVertex
    {
        public float X, Y, Z, InvW;
        public Vector3 Pw, Nw;   // world position and normal divided by w
        public Vector2 Uvw;      // UV divided by w
    }

    private struct Tri
    {
        public ScreenVertex A, B, C;
        public float Area;
        public int MinX, MaxX, MinY, MaxY;
        public int Material;
        public bool FlipNormal;
        public float SortDepth;
        public int Order;
    }

    private readonly List<Tri> _opaque = new();
    private readonly List<Tri> _blend = new();
    private readonly List<RenderMaterial> _materials = new();
    private Vector4[] _clip = new Vector4[1024];
    private readonly ClipVertex[] _poly = new ClipVertex[8];
    private readonly ClipVertex[] _polyOut = new ClipVertex[8];
    private Tri[] _opaqueArr = [];
    private Tri[] _blendArr = [];

    /// <summary>Most threads used to fill the image (1 = on the calling thread only).</summary>
    public int Threads { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    /// <summary>Rows per band; bands are the unit of parallel work.</summary>
    public int BandHeight { get; set; } = 16;

    /// <summary>Triangles drawn by the last <see cref="Render"/> (after clipping and culling).</summary>
    public int LastTriangleCount { get; private set; }

    public void Render(FrameBuffer target, IReadOnlyList<RenderBatch> batches, in Camera camera, Lighting? lighting)
    {
        _opaque.Clear();
        _blend.Clear();
        _materials.Clear();
        var viewProj = camera.ViewProjection;
        int w = target.Width, h = target.Height;
        var order = 0;

        foreach (var batch in batches)
        {
            var mat = batch.Material;
            var matIndex = _materials.Count;
            _materials.Add(mat);
            var pos = batch.Positions;
            if (_clip.Length < pos.Length) _clip = new Vector4[Math.Max(pos.Length, _clip.Length * 2)];
            // Only the vertices the indices use are needed, but transforming them all is cheaper than tracking.
            var maxIndex = 0;
            foreach (var i in batch.Indices) if (i > maxIndex) maxIndex = i;
            var count = Math.Min(pos.Length, maxIndex + 1);
            for (var i = 0; i < count; i++) _clip[i] = Vector4.Transform(new Vector4(pos[i], 1), viewProj);

            var list = mat.Alpha == AlphaMode.Blend ? _blend : _opaque;
            var idx = batch.Indices;
            for (var t = 0; t + 2 < idx.Length; t += 3)
            {
                int i0 = idx[t], i1 = idx[t + 1], i2 = idx[t + 2];
                if ((uint)i0 >= (uint)count || (uint)i1 >= (uint)count || (uint)i2 >= (uint)count) continue;
                Vector4 c0 = _clip[i0], c1 = _clip[i1], c2 = _clip[i2];
                // Trivial rejects against the frustum sides.
                if (c0.X > c0.W && c1.X > c1.W && c2.X > c2.W) continue;
                if (c0.X < -c0.W && c1.X < -c1.W && c2.X < -c2.W) continue;
                if (c0.Y > c0.W && c1.Y > c1.W && c2.Y > c2.W) continue;
                if (c0.Y < -c0.W && c1.Y < -c1.W && c2.Y < -c2.W) continue;
                if (c0.Z < 0 && c1.Z < 0 && c2.Z < 0) continue;
                if (c0.Z > c0.W && c1.Z > c1.W && c2.Z > c2.W) continue;

                _poly[0] = Make(batch, i0, c0);
                _poly[1] = Make(batch, i1, c1);
                _poly[2] = Make(batch, i2, c2);
                var n = 3;
                ClipVertex[] poly = _poly;
                if (c0.Z < 0 || c1.Z < 0 || c2.Z < 0)
                {
                    n = ClipNear(_poly, 3, _polyOut);
                    poly = _polyOut;
                    if (n < 3) continue;
                }
                for (var k = 1; k + 1 < n; k++)
                    Emit(list, poly[0], poly[k], poly[k + 1], mat, matIndex, w, h, order++);
            }
        }

        LastTriangleCount = _opaque.Count + _blend.Count;
        _opaqueArr = ToArray(_opaque, ref _opaqueArr);
        _blendArr = ToArray(_blend, ref _blendArr);
        var blendCount = _blend.Count;
        // Far first; ties keep submission order, so the result is deterministic.
        Array.Sort(_blendArr, 0, blendCount, BlendOrder.Instance);

        var bands = (h + BandHeight - 1) / BandHeight;
        var opaqueBins = Bin(_opaqueArr, _opaque.Count, bands);
        var blendBins = Bin(_blendArr, blendCount, bands);
        var eye = camera.Position;

        void RenderBand(int band)
        {
            var y0 = band * BandHeight;
            var y1 = Math.Min(h, y0 + BandHeight) - 1;
            foreach (var ti in opaqueBins[band]) Fill(target, ref _opaqueArr[ti], y0, y1, false, lighting, eye);
            foreach (var ti in blendBins[band]) Fill(target, ref _blendArr[ti], y0, y1, true, lighting, eye);
        }

        if (Threads <= 1 || bands <= 1)
            for (var b = 0; b < bands; b++) RenderBand(b);
        else
            Parallel.For(0, bands, new ParallelOptions { MaxDegreeOfParallelism = Threads }, RenderBand);
    }

    private static Tri[] ToArray(List<Tri> list, ref Tri[] buffer)
    {
        if (buffer.Length < list.Count) buffer = new Tri[Math.Max(list.Count, buffer.Length * 2)];
        list.CopyTo(buffer);
        return buffer;
    }

    private List<int>[] Bin(Tri[] tris, int count, int bands)
    {
        var bins = new List<int>[bands];
        for (var b = 0; b < bands; b++) bins[b] = new List<int>();
        for (var i = 0; i < count; i++)
        {
            var b0 = tris[i].MinY / BandHeight;
            var b1 = Math.Min(bands - 1, tris[i].MaxY / BandHeight);
            for (var b = b0; b <= b1; b++) bins[b].Add(i);
        }
        return bins;
    }

    private sealed class BlendOrder : IComparer<Tri>
    {
        public static readonly BlendOrder Instance = new();
        public int Compare(Tri a, Tri b)
        {
            var c = b.SortDepth.CompareTo(a.SortDepth);
            return c != 0 ? c : a.Order.CompareTo(b.Order);
        }
    }

    private static ClipVertex Make(in RenderBatch batch, int i, Vector4 c) => new()
    {
        C = c,
        P = batch.Positions[i],
        N = batch.Normals is { } n && i < n.Length ? n[i] : Vector3.Zero,
        Uv = batch.Uvs is { } uv && i < uv.Length ? uv[i] : Vector2.Zero,
    };

    /// <summary>Sutherland–Hodgman against z ≥ 0 (the near plane in clip space).</summary>
    private static int ClipNear(ClipVertex[] input, int n, ClipVertex[] output)
    {
        var m = 0;
        for (var i = 0; i < n; i++)
        {
            ref var a = ref input[i];
            ref var b = ref input[(i + 1) % n];
            var aIn = a.C.Z >= 0;
            var bIn = b.C.Z >= 0;
            if (aIn) output[m++] = a;
            if (aIn != bIn)
            {
                var t = a.C.Z / (a.C.Z - b.C.Z);
                output[m++] = new ClipVertex
                {
                    C = Vector4.Lerp(a.C, b.C, t),
                    P = Vector3.Lerp(a.P, b.P, t),
                    N = Vector3.Lerp(a.N, b.N, t),
                    Uv = Vector2.Lerp(a.Uv, b.Uv, t),
                };
            }
        }
        return m;
    }

    private static ScreenVertex Project(in ClipVertex v, int w, int h)
    {
        var invW = 1 / v.C.W;
        return new ScreenVertex
        {
            X = (v.C.X * invW * 0.5f + 0.5f) * w,
            Y = (0.5f - v.C.Y * invW * 0.5f) * h,
            Z = v.C.Z * invW,
            InvW = invW,
            Pw = v.P * invW,
            Nw = v.N * invW,
            Uvw = v.Uv * invW,
        };
    }

    private static void Emit(List<Tri> list, in ClipVertex v0, in ClipVertex v1, in ClipVertex v2, RenderMaterial mat,
        int matIndex, int w, int h, int order)
    {
        var a = Project(v0, w, h);
        var b = Project(v1, w, h);
        var c = Project(v2, w, h);
        // Screen y points down, so a counter-clockwise (front) triangle has a negative area here.
        var area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
        if (!(MathF.Abs(area) > 1e-9f)) return;
        var flip = false;
        if (area < 0)
        {
            (b, c) = (c, b);
            area = -area;
        }
        else
        {
            if (!mat.DoubleSided) return;
            flip = true;
        }
        var minX = (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)));
        var maxX = (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X)));
        var minY = (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)));
        var maxY = (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)));
        minX = Math.Max(minX, 0);
        minY = Math.Max(minY, 0);
        maxX = Math.Min(maxX, w - 1);
        maxY = Math.Min(maxY, h - 1);
        if (minX > maxX || minY > maxY) return;
        list.Add(new Tri
        {
            A = a, B = b, C = c, Area = area,
            MinX = minX, MaxX = maxX, MinY = minY, MaxY = maxY,
            Material = matIndex, FlipNormal = flip,
            SortDepth = (v0.C.W + v1.C.W + v2.C.W) / 3,
            Order = order,
        });
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TopLeft(float dx, float dy) => dy < 0 || (dy == 0 && dx > 0);

    private void Fill(FrameBuffer target, ref Tri t, int bandY0, int bandY1, bool blend, Lighting? lighting, Vector3 eye)
    {
        var y0 = Math.Max(t.MinY, bandY0);
        var y1 = Math.Min(t.MaxY, bandY1);
        if (y0 > y1) return;
        var mat = _materials[t.Material];
        ref readonly var a = ref t.A;
        ref readonly var b = ref t.B;
        ref readonly var c = ref t.C;
        var invArea = 1 / t.Area;

        // Edge e0: b→c (weight of a), e1: c→a (weight of b), e2: a→b (weight of c).
        float e0dx = c.X - b.X, e0dy = c.Y - b.Y;
        float e1dx = a.X - c.X, e1dy = a.Y - c.Y;
        float e2dx = b.X - a.X, e2dy = b.Y - a.Y;
        var tl0 = TopLeft(e0dx, e0dy);
        var tl1 = TopLeft(e1dx, e1dy);
        var tl2 = TopLeft(e2dx, e2dy);

        var w = target.Width;
        var color = target.Color;
        var depth = target.Depth;
        var tex = mat.Texture;
        var baseColor = mat.BaseColor;
        var mask = mat.Alpha == AlphaMode.Mask;

        for (var y = y0; y <= y1; y++)
        {
            var py = y + 0.5f;
            var px0 = t.MinX + 0.5f;
            var w0 = e0dx * (py - b.Y) - e0dy * (px0 - b.X);
            var w1 = e1dx * (py - c.Y) - e1dy * (px0 - c.X);
            var w2 = e2dx * (py - a.Y) - e2dy * (px0 - a.X);
            var row = y * w;
            for (var x = t.MinX; x <= t.MaxX; x++, w0 -= e0dy, w1 -= e1dy, w2 -= e2dy)
            {
                if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                if ((w0 == 0 && !tl0) || (w1 == 0 && !tl1) || (w2 == 0 && !tl2)) continue;
                var la = w0 * invArea;
                var lb = w1 * invArea;
                var lc = w2 * invArea;
                var z = la * a.Z + lb * b.Z + lc * c.Z;
                var i = row + x;
                if (!(z < depth[i]) || z < 0) continue;

                var invW = la * a.InvW + lb * b.InvW + lc * c.InvW;
                var wv = 1 / invW;
                var uv = (la * a.Uvw + lb * b.Uvw + lc * c.Uvw) * wv;
                var albedo = baseColor;
                if (tex is not null) albedo *= tex.Sample(uv.X, uv.Y);
                var alpha = albedo.W;
                if (mask && alpha < mat.AlphaCutoff) continue;
                if (blend && alpha < AlphaEpsilon) continue;

                Vector3 rgb;
                if (mat.Unlit || lighting is null)
                    rgb = new Vector3(albedo.X, albedo.Y, albedo.Z);
                else
                {
                    var p = (la * a.Pw + lb * b.Pw + lc * c.Pw) * wv;
                    var n = (la * a.Nw + lb * b.Nw + lc * c.Nw) * wv;
                    var len = n.Length();
                    n = len > 1e-12f ? n / len : Vector3.UnitZ;
                    var toEye = Vector3.Normalize(eye - p);
                    if (t.FlipNormal || (mat.DoubleSided && Vector3.Dot(n, toEye) < 0)) n = -n;
                    rgb = lighting.Shade(new Vector3(albedo.X, albedo.Y, albedo.Z), n, toEye);
                }

                if (!blend)
                {
                    depth[i] = z;
                    color[i] = 0xFF000000u | ((uint)ColorSpace.ToSrgbByte(rgb.X) << 16)
                               | ((uint)ColorSpace.ToSrgbByte(rgb.Y) << 8) | ColorSpace.ToSrgbByte(rgb.Z);
                }
                else
                {
                    alpha = Math.Min(1, alpha);
                    var d = color[i];
                    var keep = 1 - alpha;
                    uint Ch(float src, int s) =>
                        (uint)Math.Min(255, (int)(ColorSpace.ToSrgbByte(src) * alpha + ((d >> s) & 0xFF) * keep + 0.5f)) << s;
                    var outA = (uint)Math.Min(255, (int)(255 * alpha + ((d >> 24) & 0xFF) * keep + 0.5f));
                    color[i] = (outA << 24) | Ch(rgb.X, 16) | Ch(rgb.Y, 8) | Ch(rgb.Z, 0);
                }
            }
        }
    }
}
