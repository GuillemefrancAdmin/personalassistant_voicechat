using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PersonalAssistant.VoiceChat.Core.Face3D;

namespace PersonalAssistant.VoiceChat.App.Controls;

/// <summary>Decodes the images stored in face models (PNG, JPEG, …) with WPF's codecs, off the UI thread.</summary>
public sealed class WpfTextureDecoder : ITextureDecoder
{
    public static readonly WpfTextureDecoder Instance = new();

    public DecodedImage? Decode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes.ToArray(), writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapSource frame = decoder.Frames[0];
            if (frame.Format != PixelFormats.Bgra32) frame = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            int w = frame.PixelWidth, h = frame.PixelHeight;
            var pixels = new uint[w * h];
            frame.CopyPixels(pixels, w * 4, 0);
            return new DecodedImage(w, h, pixels);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
