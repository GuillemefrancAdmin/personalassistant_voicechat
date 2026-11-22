using System.Numerics;
using PersonalAssistant.VoiceChat.Core.Face3D;

namespace PersonalAssistant.VoiceChat.Core.Tests;

internal static class Meshes
{
    public static readonly RenderMaterial White = new() { Unlit = true, DoubleSided = true };

    /// <summary>A camera whose world x/y are screen pixels (y down), looking at z = −1.</summary>
    public static Camera Pixels(int w, int h) =>
        new(Matrix4x4.Identity, Matrix4x4.CreateOrthographicOffCenter(0, w, h, 0, 0.1f, 10f), new Vector3(w / 2f, h / 2f, 10));

    public static RenderBatch Tri(Vector3 a, Vector3 b, Vector3 c, RenderMaterial? m = null) =>
        new([a, b, c], null, null, [0, 1, 2], m ?? White);

    /// <summary>A quad from corners in order (two triangles 0-1-2, 0-2-3) with UVs (0,0) (0,1) (1,1) (1,0).</summary>
    public static RenderBatch Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, RenderMaterial m, Vector3? normal = null)
    {
        var n = normal ?? Vector3.UnitZ;
        return new([p0, p1, p2, p3], [n, n, n, n], [new(0, 0), new(0, 1), new(1, 1), new(1, 0)], [0, 1, 2, 0, 2, 3], m);
    }

    /// <summary>A UV sphere with outward normals and counter-clockwise (front) faces outside.</summary>
    public static RenderBatch Sphere(Vector3 center, float r, RenderMaterial m, int rings = 32, int segments = 48)
    {
        var pos = new List<Vector3>();
        var nor = new List<Vector3>();
        for (var i = 0; i <= rings; i++)
        {
            var th = MathF.PI * i / rings;
            for (var j = 0; j <= segments; j++)
            {
                var ph = 2 * MathF.PI * j / segments;
                var n = new Vector3(MathF.Sin(th) * MathF.Cos(ph), MathF.Cos(th), MathF.Sin(th) * MathF.Sin(ph));
                nor.Add(n);
                pos.Add(center + n * r);
            }
        }
        var idx = new List<int>();
        void Add(int a, int b, int c)
        {
            var fn = Vector3.Cross(pos[b] - pos[a], pos[c] - pos[a]);
            if (fn.LengthSquared() < 1e-14f) return;
            if (Vector3.Dot(fn, pos[a] - center) < 0) (b, c) = (c, b);
            idx.AddRange([a, b, c]);
        }
        for (var i = 0; i < rings; i++)
        for (var j = 0; j < segments; j++)
        {
            var a = i * (segments + 1) + j;
            var b = a + segments + 1;
            Add(a, b, a + 1);
            Add(a + 1, b, b + 1);
        }
        return new(pos.ToArray(), nor.ToArray(), null, idx.ToArray(), m);
    }

    public static Texture Solid(uint argb, int w = 2, int h = 2) => new(w, h, Enumerable.Repeat(argb, w * h).ToArray());

    public static bool Covered(FrameBuffer f, int x, int y) => (f.Color[y * f.Width + x] >> 24) != 0;

    public static (int R, int G, int B, int A) Rgba(FrameBuffer f, int x, int y)
    {
        var p = f.Color[y * f.Width + x];
        return ((int)((p >> 16) & 0xFF), (int)((p >> 8) & 0xFF), (int)(p & 0xFF), (int)(p >> 24));
    }

    public static FrameBuffer Render(int w, int h, Camera cam, Lighting? light, params RenderBatch[] batches)
    {
        var f = new FrameBuffer(w, h);
        f.Clear();
        new Rasterizer().Render(f, batches, cam, light);
        return f;
    }

    public static Vector2 ToScreen(Camera cam, Vector3 p, int w, int h)
    {
        var c = Vector4.Transform(new Vector4(p, 1), cam.ViewProjection);
        return new((c.X / c.W * 0.5f + 0.5f) * w, (0.5f - c.Y / c.W * 0.5f) * h);
    }
}

public class RasterizerTests
{
    private static Vector3 P(float x, float y, float z = -1) => new(x, y, z);

    [Fact]
    public void A_triangle_covers_exactly_the_pixels_whose_centres_are_inside()
    {
        var f = Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, Meshes.Tri(P(0, 0), P(0, 4), P(4, 0)));
        var covered = new HashSet<(int, int)>();
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
            if (Meshes.Covered(f, x, y)) covered.Add((x, y));
        Assert.Equal(new HashSet<(int, int)> { (0, 0), (1, 0), (2, 0), (0, 1), (1, 1), (0, 2) }, covered);
    }

    [Fact]
    public void Two_triangles_sharing_an_edge_cover_every_pixel_once()
    {
        // Diagonal through pixel centres: the top-left rule must give each such pixel to exactly one triangle.
        var first = Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, Meshes.Tri(P(0, 0), P(0, 8), P(8, 8)));
        var second = Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, Meshes.Tri(P(0, 0), P(8, 8), P(8, 0)));
        for (var y = 0; y < 8; y++)
        for (var x = 0; x < 8; x++)
            Assert.True(Meshes.Covered(first, x, y) ^ Meshes.Covered(second, x, y), $"pixel {x},{y}");
    }

    [Fact]
    public void A_nearer_triangle_hides_a_farther_one_in_either_order()
    {
        var green = new RenderMaterial { Unlit = true, DoubleSided = true, BaseColor = new(0, 1, 0, 1) };
        var red = new RenderMaterial { Unlit = true, DoubleSided = true, BaseColor = new(1, 0, 0, 1) };
        var near = Meshes.Tri(P(0, 0, -1), P(0, 8, -1), P(8, 0, -1), green);
        var far = Meshes.Tri(P(0, 0, -3), P(0, 8, -3), P(8, 0, -3), red);
        foreach (var batches in new[] { new[] { near, far }, new[] { far, near } })
        {
            var f = Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, batches);
            Assert.Equal((0, 255, 0, 255), Meshes.Rgba(f, 1, 1));
        }
    }

    [Fact]
    public void Back_faces_are_culled_unless_double_sided()
    {
        var oneSided = new RenderMaterial { Unlit = true };
        // On screen (y down) a clockwise triangle is a back face.
        var back = new[] { P(0, 0), P(8, 0), P(0, 8) };
        var front = new[] { P(0, 0), P(0, 8), P(8, 0) };
        Assert.False(Meshes.Covered(Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, Meshes.Tri(back[0], back[1], back[2], oneSided)), 1, 1));
        Assert.True(Meshes.Covered(Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, Meshes.Tri(front[0], front[1], front[2], oneSided)), 1, 1));
        Assert.True(Meshes.Covered(Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, Meshes.Tri(back[0], back[1], back[2])), 1, 1));
    }

    [Fact]
    public void A_textured_quad_seen_at_an_angle_samples_the_right_texels()
    {
        // Eight horizontal stripes, alternating black and white, on a floor tilted 60° away from the camera.
        var stripes = new uint[8];
        for (var i = 0; i < 8; i++) stripes[i] = i % 2 == 0 ? 0xFF000000u : 0xFFFFFFFFu;
        var mat = new RenderMaterial { Unlit = true, DoubleSided = true, Texture = new Texture(1, 8, stripes) };
        const int w = 128, h = 128;
        var cam = new Camera(Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY),
            Matrix4x4.CreatePerspectiveFieldOfView(1.0f, 1, 0.1f, 100), Vector3.Zero);
        var tilt = Matrix4x4.CreateRotationX(-MathF.PI / 3) * Matrix4x4.CreateTranslation(0, 0, -3);
        Vector3 Corner(float u, float v) => Vector3.Transform(new Vector3(u * 2 - 1, 1 - v * 2, 0), tilt);
        var quad = Meshes.Quad(Corner(0, 0), Corner(0, 1), Corner(1, 1), Corner(1, 0), mat);
        var f = Meshes.Render(w, h, cam, null, quad);
        for (var k = 0; k < 8; k++)
        {
            var s = Meshes.ToScreen(cam, Corner(0.5f, (k + 0.5f) / 8), w, h);
            var (r, _, _, a) = Meshes.Rgba(f, (int)s.X, (int)s.Y);
            Assert.Equal(255, a);
            if (k % 2 == 0) Assert.True(r < 80, $"stripe {k} should be black, was {r}");
            else Assert.True(r > 175, $"stripe {k} should be white, was {r}");
        }
    }

    [Fact]
    public void A_floor_crossing_the_near_plane_is_clipped_cleanly()
    {
        const int w = 64, h = 64;
        var cam = new Camera(Matrix4x4.CreateLookAt(Vector3.Zero, -Vector3.UnitZ, Vector3.UnitY),
            Matrix4x4.CreatePerspectiveFieldOfView(1.2f, 1, 0.1f, 1000), Vector3.Zero);
        // A floor under the camera, from behind it to far ahead.
        var floor = Meshes.Quad(new(-50, -1, 5), new(50, -1, 5), new(50, -1, -500), new(-50, -1, -500), Meshes.White);
        var f = Meshes.Render(w, h, cam, null, floor);
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (y < h / 2 - 1) Assert.False(Meshes.Covered(f, x, y), $"sky {x},{y}");
            if (y > h / 2 + 2) Assert.True(Meshes.Covered(f, x, y), $"floor {x},{y}");
        }
    }

    [Fact]
    public void Cut_out_pixels_are_skipped_and_let_what_is_behind_show()
    {
        // Left half transparent, right half opaque.
        var tex = new Texture(2, 1, [0x00FFFFFFu, 0xFFFFFFFFu]);
        var cut = new RenderMaterial { Unlit = true, DoubleSided = true, Texture = tex, Alpha = AlphaMode.Mask };
        var blue = new RenderMaterial { Unlit = true, DoubleSided = true, BaseColor = new(0, 0, 1, 1) };
        var front = Meshes.Quad(P(0, 0, -1), P(0, 8, -1), P(8, 8, -1), P(8, 0, -1), cut);
        var back = Meshes.Quad(P(0, 0, -3), P(0, 8, -3), P(8, 8, -3), P(8, 0, -3), blue);
        var f = Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, front, back);
        Assert.Equal((0, 0, 255, 255), Meshes.Rgba(f, 0, 4));   // through the hole
        Assert.Equal((255, 255, 255, 255), Meshes.Rgba(f, 7, 4));
    }

    [Fact]
    public void Blended_pixels_mix_with_what_is_behind_and_are_hidden_by_nearer_opaque_ones()
    {
        var halfRed = new RenderMaterial { Unlit = true, DoubleSided = true, BaseColor = new(1, 0, 0, 0.5f), Alpha = AlphaMode.Blend };
        var blue = new RenderMaterial { Unlit = true, DoubleSided = true, BaseColor = new(0, 0, 1, 1) };
        var glass = Meshes.Quad(P(0, 0, -2), P(0, 8, -2), P(8, 8, -2), P(8, 0, -2), halfRed);
        var wall = Meshes.Quad(P(0, 0, -3), P(0, 8, -3), P(8, 8, -3), P(8, 0, -3), blue);
        var cover = Meshes.Quad(P(4, 0, -1), P(4, 8, -1), P(8, 8, -1), P(8, 0, -1), blue);
        var f = Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, glass, wall, cover);
        var (r, g, b, a) = Meshes.Rgba(f, 1, 4);
        Assert.InRange(r, 120, 135);
        Assert.Equal(0, g);
        Assert.InRange(b, 120, 135);
        Assert.Equal(255, a);
        Assert.Equal((0, 0, 255, 255), Meshes.Rgba(f, 6, 4));   // the nearer opaque quad hides the glass

        // Over nothing, a blended pixel is half transparent (premultiplied).
        var alone = Meshes.Render(8, 8, Meshes.Pixels(8, 8), null, glass);
        var p = Meshes.Rgba(alone, 1, 1);
        Assert.InRange(p.A, 126, 129);
        Assert.InRange(p.R, 126, 129);
    }

    [Fact]
    public void One_thread_and_eight_threads_give_identical_images()
    {
        var light = new Lighting();
        var cam = HeadCamera.Frame(Vector3.Zero, 2.2f, 97f / 83f);
        var tex = new Texture(4, 4, Enumerable.Range(0, 16).Select(i => 0xFF000000u | (uint)(i * 0x0F0B07)).ToArray());
        var sphere = Meshes.Sphere(Vector3.Zero, 1, new RenderMaterial { Texture = tex });
        var glass = Meshes.Sphere(new Vector3(0.3f, 0.2f, 0.4f), 0.5f, new RenderMaterial { BaseColor = new(0.2f, 0.6f, 1, 0.4f), Alpha = AlphaMode.Blend });
        uint[] Run(int threads)
        {
            var f = new FrameBuffer(97, 83);
            f.Clear();
            new Rasterizer { Threads = threads, BandHeight = 7 }.Render(f, [sphere, glass], cam, light);
            return f.Color;
        }
        var one = Run(1);
        Assert.Contains(one, p => p != 0);
        Assert.Equal(one, Run(8));
    }

    [Fact]
    public void Downsampling_averages_two_by_two()
    {
        var f = new FrameBuffer(2, 2);
        f.Color[0] = 0xFF000000; f.Color[1] = 0xFFFFFFFF; f.Color[2] = 0xFF000000; f.Color[3] = 0xFFFFFFFF;
        var half = new FrameBuffer(1, 1);
        f.DownsampleInto(half);
        Assert.Equal(0xFF808080u, half.Color[0]);
    }

    [Fact]
    public void Large_textures_are_scaled_down_on_load()
    {
        var t = Texture.FromImage(new DecodedImage(4096, 2048, new uint[4096 * 2048]));
        Assert.Equal(1024, t.Width);
        Assert.Equal(512, t.Height);
    }
}

public class ShadingTests
{
    private static (int X, int Y, float L)[] Pixels(FrameBuffer f)
    {
        var list = new List<(int, int, float)>();
        for (var y = 0; y < f.Height; y++)
        for (var x = 0; x < f.Width; x++)
        {
            var (r, g, b, a) = Meshes.Rgba(f, x, y);
            if (a == 255) list.Add((x, y, r + g + b));
        }
        return list.ToArray();
    }

    [Fact]
    public void A_lit_sphere_is_brightest_towards_the_key_light_and_darkest_opposite()
    {
        const int s = 96;
        var light = new Lighting { RimStrength = 0 };
        var cam = HeadCamera.Frame(Vector3.Zero, 2.4f, 1);
        var f = Meshes.Render(s, s, cam, light, Meshes.Sphere(Vector3.Zero, 1, new RenderMaterial { BaseColor = new(0.8f, 0.8f, 0.8f, 1) }));
        var px = Pixels(f);
        var bright = px.MaxBy(p => p.L);
        var dark = px.MinBy(p => p.L);
        var key = new Vector2(light.KeyDirection.X, -light.KeyDirection.Y);   // screen y points down
        var toBright = Vector2.Normalize(new Vector2(bright.X - s / 2f, bright.Y - s / 2f));
        var toDark = Vector2.Normalize(new Vector2(dark.X - s / 2f, dark.Y - s / 2f));
        Assert.True(Vector2.Dot(toBright, Vector2.Normalize(key)) > 0.7f, $"brightest at {bright.X},{bright.Y}");
        Assert.True(Vector2.Dot(toDark, Vector2.Normalize(key)) < -0.5f, $"darkest at {dark.X},{dark.Y}");
    }

    [Fact]
    public void The_rim_colour_shows_on_the_silhouette()
    {
        const int s = 96;
        var light = new Lighting { RimColor = new(0, 0.2f, 1), RimStrength = 1.5f };
        var cam = HeadCamera.Frame(Vector3.Zero, 2.4f, 1);
        var f = Meshes.Render(s, s, cam, light, Meshes.Sphere(Vector3.Zero, 1, new RenderMaterial { BaseColor = new(0, 0, 0, 1) }));
        // Just inside the right edge of the disc, and its centre.
        var edgeX = Enumerable.Range(0, s).Last(x => Meshes.Covered(f, x, s / 2)) - 1;
        var edge = Meshes.Rgba(f, edgeX, s / 2);
        var centre = Meshes.Rgba(f, s / 2, s / 2);
        Assert.True(edge.B > 120 && edge.B > edge.R + 60, $"edge {edge}");
        Assert.True(centre.B < 40, $"centre {centre}");
    }

    [Fact]
    public void The_framing_puts_a_head_at_85_percent_of_the_view_height()
    {
        var center = new Vector3(0.1f, 1.45f, 0.02f);
        const float height = 0.32f;
        var cam = HeadCamera.Frame(center, height, 1.4f);
        var top = Meshes.ToScreen(cam, center + new Vector3(0, height / 2, 0), 140, 100);
        var bottom = Meshes.ToScreen(cam, center - new Vector3(0, height / 2, 0), 140, 100);
        Assert.InRange((bottom.Y - top.Y) / 100f, 0.84f, 0.86f);
        Assert.InRange(Meshes.ToScreen(cam, center, 140, 100).X, 69.9f, 70.1f);
    }
}
