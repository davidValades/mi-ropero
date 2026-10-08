using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using System.Windows.Media.Imaging;

namespace Wardrobe.App;

internal static class PhotoBitmapLoader
{
    public static bool CanLoad(string path)
    {
        try { Load(path, 32); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or
            UnknownImageFormatException or ImageFormatException) { return false; }
    }
    public static BitmapImage Load(string path, int? decodePixelWidth = null)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Span<byte> header = stackalloc byte[12];
        if (source.Length >= 12)
        {
            source.ReadExactly(header);
            if (header[..4].SequenceEqual("RIFF"u8) && header[8..].SequenceEqual("WEBP"u8) &&
                (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(header[4..8]) + 8 > source.Length)
                throw new IOException("La imagen WebP está incompleta.");
            source.Position = 0;
        }
        try { return Decode(source, decodePixelWidth); }
        catch (Exception ex) when (ex is UnknownImageFormatException or ImageFormatException)
        { throw new IOException("La imagen está dañada o incompleta.", ex); }
    }

    private static BitmapImage Decode(Stream source, int? decodePixelWidth)
    {
        using var image = Image.Load<Rgba32>(source);
        using var png = new MemoryStream();
        image.SaveAsPng(png);
        png.Position = 0;

        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        if (decodePixelWidth is > 0) bitmap.DecodePixelWidth = decodePixelWidth.Value;
        bitmap.StreamSource = png;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }
}
