using System.Windows;
using System.Windows.Controls;

namespace Wardrobe.App;

public sealed class GalleryPhotoFrame : Border
{
    protected override Size MeasureOverride(Size constraint)
    {
        var width = double.IsFinite(constraint.Width) ? constraint.Width : 180;
        var size = new Size(width, width * 1.25);
        base.MeasureOverride(size);
        return size;
    }
}
