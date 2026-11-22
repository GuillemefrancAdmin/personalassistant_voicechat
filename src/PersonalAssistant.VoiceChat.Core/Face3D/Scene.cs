using System.Numerics;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

public enum AlphaMode { Opaque, Mask, Blend }

/// <summary>How a batch of triangles looks: a base colour (linear) times an optional sRGB texture.</summary>
public sealed class RenderMaterial
{
    public Vector4 BaseColor { get; init; } = Vector4.One;
    public Texture? Texture { get; init; }
    public AlphaMode Alpha { get; init; } = AlphaMode.Opaque;
    public float AlphaCutoff { get; init; } = 0.5f;
    public bool DoubleSided { get; init; }
    /// <summary>Drawn with its colour only, no lighting (tests, flat parts).</summary>
    public bool Unlit { get; init; }
}

/// <summary>Triangles in world space. The arrays may be longer than what <see cref="Indices"/> uses (reused buffers);
/// <see cref="Normals"/> and <see cref="Uvs"/> are indexed like <see cref="Positions"/>. glTF winding: counter-clockwise
/// is the front.</summary>
public readonly record struct RenderBatch(Vector3[] Positions, Vector3[]? Normals, Vector2[]? Uvs, int[] Indices, RenderMaterial Material);

/// <summary>Where the scene is seen from.</summary>
public readonly record struct Camera(Matrix4x4 View, Matrix4x4 Projection, Vector3 Position)
{
    public Matrix4x4 ViewProjection => View * Projection;
}

/// <summary>A colour buffer (premultiplied BGRA32, 0xAARRGGBB per pixel, as WPF's Pbgra32 expects) and a depth buffer
/// (0 near, 1 far).</summary>
public sealed class FrameBuffer
{
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint[] Color { get; private set; } = [];
    public float[] Depth { get; private set; } = [];

    public FrameBuffer(int width, int height) => Resize(width, height);

    public void Resize(int width, int height)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        if (width == Width && height == Height) return;
        Width = width;
        Height = height;
        Color = new uint[width * height];
        Depth = new float[width * height];
    }

    public void Clear(uint color = 0)
    {
        Array.Fill(Color, color);
        Array.Fill(Depth, 1f);
    }

    /// <summary>Halves this buffer into <paramref name="target"/> (2×2 box filter on premultiplied colour), for supersampling.</summary>
    public void DownsampleInto(FrameBuffer target)
    {
        target.Resize(Width / 2, Height / 2);
        int tw = target.Width, th = target.Height;
        var src = Color;
        var dst = target.Color;
        for (var y = 0; y < th; y++)
        {
            var r0 = y * 2 * Width;
            var r1 = r0 + Width;
            for (var x = 0; x < tw; x++)
            {
                var i = x * 2;
                uint a = src[r0 + i], b = src[r0 + i + 1], c = src[r1 + i], d = src[r1 + i + 1];
                uint Ch(int s) => ((((a >> s) & 0xFF) + ((b >> s) & 0xFF) + ((c >> s) & 0xFF) + ((d >> s) & 0xFF) + 2) >> 2) << s;
                dst[y * tw + x] = Ch(24) | Ch(16) | Ch(8) | Ch(0);
            }
        }
    }
}
