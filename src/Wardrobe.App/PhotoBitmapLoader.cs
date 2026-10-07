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
            UnknownImageFormatException or InvalidImageContentException) { return false; }
    }
    public static BitmapImage Load(string path, int? decodePixelWidth = null)
    {
        using var image = Image.Load<Rgba32>(path);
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
