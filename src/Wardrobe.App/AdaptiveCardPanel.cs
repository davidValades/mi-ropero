using System.Windows;
using System.Windows.Controls;

namespace Wardrobe.App;

/// <summary>A small responsive grid for short collections of outfit cards, not the virtualized garment catalog.</summary>
public sealed class AdaptiveCardPanel : Panel
{
    public double MinimumCardWidth { get; set; } = 280;
    public int MaximumColumns { get; set; } = 3;
    private const double Gap = 16;
    private int Columns(double width) => double.IsFinite(width)
        ? Math.Clamp((int)Math.Floor((width + Gap) / (MinimumCardWidth + Gap)), 1, MaximumColumns) : 1;
    protected override Size MeasureOverride(Size availableSize)
    {
        var visible = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToArray();
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinimumCardWidth;
        var columns = Columns(width); var cardWidth = Math.Max(0, (width - Gap * (columns - 1)) / columns);
        var height = 0d;
        for (var i = 0; i < visible.Length; i += columns)
        {
            var rowHeight = 0d;
            for (var j = i; j < Math.Min(i + columns, visible.Length); j++)
            {
                visible[j].Measure(new(cardWidth, double.PositiveInfinity));
                rowHeight = Math.Max(rowHeight, visible[j].DesiredSize.Height);
            }
            height += rowHeight + (i == 0 ? 0 : Gap);
        }
        return new(width, height);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var visible = InternalChildren.Cast<UIElement>().Where(c => c.Visibility != Visibility.Collapsed).ToArray();
        var columns = Columns(finalSize.Width); var cardWidth = Math.Max(0, (finalSize.Width - Gap * (columns - 1)) / columns);
        var top = 0d;
        for (var i = 0; i < visible.Length; i += columns)
        {
            var rowHeight = visible.Skip(i).Take(columns).Max(c => c.DesiredSize.Height);
            for (var j = i; j < Math.Min(i + columns, visible.Length); j++)
                visible[j].Arrange(new Rect((j - i) * (cardWidth + Gap), top, cardWidth, rowHeight));
            top += rowHeight + Gap;
        }
        return finalSize;
    }
}
