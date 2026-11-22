using System.Numerics;

namespace PersonalAssistant.VoiceChat.Core.Face3D;

/// <summary>An image decoded to straight (not premultiplied) BGRA32, one <see cref="uint"/> per pixel
/// (0xAARRGGBB, which is B, G, R, A in memory).</summary>
public sealed record DecodedImage(int Width, int Height, uint[] Pixels);

/// <summary>Turns the bytes of an image stored in a model (PNG, JPEG…) into pixels. Core has no image codecs;
/// the app implements this with WPF's decoders, tests with a fake.</summary>
public interface ITextureDecoder
{
    /// <summary>Returns null when the bytes cannot be decoded.</summary>
    DecodedImage? Decode(ReadOnlySpan<byte> bytes);
}

/// <summary>A colour texture sampled with bilinear filtering and repeat wrapping. Colours are stored as sRGB bytes
/// and returned in linear light for shading.</summary>
public sealed class Texture
{
    public const int MaxSize = 1024;

    private static readonly float[] SrgbToLinear = BuildSrgbTable();

    public int Width { get; }
    public int Height { get; }
    public uint[] Pixels { get; }

    public Texture(int width, int height, uint[] pixels)
    {
        if (width <= 0 || height <= 0 || pixels.Length < width * height)
            throw new ArgumentException("Texture size does not match its pixels.");
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    /// <summary>A texture from a decoded image, halved (box filter) until neither side exceeds <paramref name="maxSize"/>.</summary>
    public static Texture FromImage(DecodedImage image, int maxSize = MaxSize)
    {
        int w = image.Width, h = image.Height;
        var px = image.Pixels;
        while (w > maxSize || h > maxSize)
        {
            int nw = Math.Max(1, w / 2), nh = Math.Max(1, h / 2);
            var next = new uint[nw * nh];
            for (var y = 0; y < nh; y++)
            for (var x = 0; x < nw; x++)
            {
                int x0 = Math.Min(w - 1, x * 2), x1 = Math.Min(w - 1, x * 2 + 1);
                int y0 = Math.Min(h - 1, y * 2), y1 = Math.Min(h - 1, y * 2 + 1);
                next[y * nw + x] = Average4(px[y0 * w + x0], px[y0 * w + x1], px[y1 * w + x0], px[y1 * w + x1]);
            }
            px = next;
            w = nw;
            h = nh;
        }
        return new Texture(w, h, px);
    }

    /// <summary>Bilinear sample at (u, v), repeat wrap. RGB in linear light, A in 0–1.</summary>
    public Vector4 Sample(float u, float v)
    {
        var fx = u * Width - 0.5f;
        var fy = v * Height - 0.5f;
        if (!float.IsFinite(fx) || !float.IsFinite(fy)) return Vector4.One;
        var x0f = MathF.Floor(fx);
        var y0f = MathF.Floor(fy);
        var tx = fx - x0f;
        var ty = fy - y0f;
        var x0 = Wrap((int)x0f, Width);
        var y0 = Wrap((int)y0f, Height);
        var x1 = x0 + 1 == Width ? 0 : x0 + 1;
        var y1 = y0 + 1 == Height ? 0 : y0 + 1;
        var a = Unpack(Pixels[y0 * Width + x0]);
        var b = Unpack(Pixels[y0 * Width + x1]);
        var c = Unpack(Pixels[y1 * Width + x0]);
        var d = Unpack(Pixels[y1 * Width + x1]);
        var top = Vector4.Lerp(a, b, tx);
        var bottom = Vector4.Lerp(c, d, tx);
        return Vector4.Lerp(top, bottom, ty);
    }

    private static int Wrap(int i, int n)
    {
        i %= n;
        return i < 0 ? i + n : i;
    }

    private static Vector4 Unpack(uint p) => new(
        SrgbToLinear[(p >> 16) & 0xFF], SrgbToLinear[(p >> 8) & 0xFF], SrgbToLinear[p & 0xFF], ((p >> 24) & 0xFF) / 255f);

    private static uint Average4(uint a, uint b, uint c, uint d)
    {
        uint Ch(int s) => ((((a >> s) & 0xFF) + ((b >> s) & 0xFF) + ((c >> s) & 0xFF) + ((d >> s) & 0xFF) + 2) / 4) << s;
        return Ch(24) | Ch(16) | Ch(8) | Ch(0);
    }

    private static float[] BuildSrgbTable()
    {
        var t = new float[256];
        for (var i = 0; i < 256; i++) t[i] = ColorSpace.ToLinear(i / 255f);
        return t;
    }
}

/// <summary>sRGB ↔ linear conversions.</summary>
public static class ColorSpace
{
    private const int TableSize = 4096;
    private static readonly byte[] LinearToSrgbTable = BuildTable();

    public static float ToLinear(float s) => s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f);

    public static float ToSrgb(float l) => l <= 0.0031308f ? l * 12.92f : 1.055f * MathF.Pow(l, 1 / 2.4f) - 0.055f;

    /// <summary>Linear 0–1 (clamped) to an sRGB byte, through a table.</summary>
    public static byte ToSrgbByte(float l)
    {
        if (!(l > 0)) return 0;
        if (l >= 1) return 255;
        return LinearToSrgbTable[(int)(l * (TableSize - 1) + 0.5f)];
    }

    private static byte[] BuildTable()
    {
        var t = new byte[TableSize];
        for (var i = 0; i < TableSize; i++)
            t[i] = (byte)Math.Clamp((int)MathF.Round(ToSrgb(i / (float)(TableSize - 1)) * 255f), 0, 255);
        return t;
    }
}
