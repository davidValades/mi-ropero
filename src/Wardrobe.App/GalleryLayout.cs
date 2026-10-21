namespace Wardrobe.App;

public enum GalleryDensity { Small, Medium, Large }

public readonly record struct GalleryLayout(int Columns, double CardWidth, double RowHeight, double Gap)
{
    public static GalleryLayout Calculate(double viewportWidth, GalleryDensity density)
    {
        var width = double.IsFinite(viewportWidth) ? Math.Max(1, viewportWidth) : 900;
        const double gap = 16;
        var minimum = density switch { GalleryDensity.Small => 136, GalleryDensity.Large => 230, _ => 164 };
        var columns = Math.Clamp((int)((width + gap) / (minimum + gap)), 1, 6);
        var card = Math.Max(1, (width - (columns - 1) * gap) / columns);
        return new(columns, card, card * 1.25 + 66 + gap, gap);
    }
}
