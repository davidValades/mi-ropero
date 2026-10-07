using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;

namespace Wardrobe.App;

/// <summary>Decode into memory instead of WPF's URI cache, which can keep the source file locked.</summary>
public sealed class PhotoPathConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not string path || !File.Exists(path)) return null;
        try { return PhotoBitmapLoader.Load(path, 480); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SixLabors.ImageSharp.UnknownImageFormatException or SixLabors.ImageSharp.InvalidImageContentException)
        { return null; }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => DependencyProperty.UnsetValue;
}
