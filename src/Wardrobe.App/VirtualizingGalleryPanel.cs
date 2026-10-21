using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Wardrobe.App;

/// <summary>A flat selector with row-based viewport virtualization; item identity never belongs to a row.</summary>
public sealed class VirtualizingGalleryPanel : VirtualizingPanel, IScrollInfo
{
    public static readonly DependencyProperty DensityProperty = DependencyProperty.Register(nameof(Density), typeof(GalleryDensity),
        typeof(VirtualizingGalleryPanel), new FrameworkPropertyMetadata(GalleryDensity.Medium, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public GalleryDensity Density { get => (GalleryDensity)GetValue(DensityProperty); set => SetValue(DensityProperty, value); }
    private GalleryLayout _layout;
    private int _firstIndex;
    public int Columns => _layout.Columns;
    public int FirstVisibleIndex => _layout.Columns * (int)(VerticalOffset / Math.Max(1, _layout.RowHeight));
    public bool CanHorizontallyScroll { get; set; }
    public bool CanVerticallyScroll { get; set; }
    public double ExtentHeight { get; private set; }
    public double ExtentWidth => ViewportWidth;
    public double ViewportHeight { get; private set; }
    public double ViewportWidth { get; private set; }
    public double HorizontalOffset => 0;
    public double VerticalOffset { get; private set; }
    public ScrollViewer? ScrollOwner { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? Math.Max(1, availableSize.Width) : 900;
        var height = double.IsFinite(availableSize.Height) ? Math.Max(1, availableSize.Height) : 600;
        var owner = ItemsControl.GetItemsOwner(this);
        var count = owner?.Items.Count ?? 0;
        var next = GalleryLayout.Calculate(width, Density);
        var anchor = FirstVisibleIndex;
        if (_layout.Columns > 0 && (next.Columns != _layout.Columns || Math.Abs(next.CardWidth - _layout.CardWidth) > .1))
            VerticalOffset = (anchor / next.Columns) * next.RowHeight;
        _layout = next; ViewportWidth = width; ViewportHeight = height;
        ExtentHeight = Math.Ceiling((double)count / next.Columns) * next.RowHeight;
        VerticalOffset = Math.Clamp(VerticalOffset, 0, Math.Max(0, ExtentHeight - height));
        _firstIndex = Math.Max(0, FirstVisibleIndex - next.Columns);
        var last = Math.Min(count - 1, ((int)Math.Ceiling((VerticalOffset + height) / next.RowHeight) + 1) * next.Columns - 1);
        // Accessing InternalChildren initializes the generator connection on the first measure.
        _ = InternalChildren;
        var generator = (IRecyclingItemContainerGenerator)ItemContainerGenerator;
        // Recycle by generator position (realized child index), never by data index.
        for (var child = InternalChildren.Count - 1; child >= 0; child--)
        {
            var index = owner!.ItemContainerGenerator.IndexFromContainer(InternalChildren[child]);
            var position = generator.GeneratorPositionFromIndex(index);
            if (index >= _firstIndex && index <= last) continue;
            generator.Recycle(position, 1);
            RemoveInternalChildRange(child, 1);
        }
        if (count > 0)
        {
            var start = generator.GeneratorPositionFromIndex(_firstIndex);
            var childIndex = start.Offset == 0 ? start.Index : start.Index + 1;
            using (generator.StartAt(start, GeneratorDirection.Forward, true))
            {
                for (var index = _firstIndex; index <= last; index++, childIndex++)
                {
                    var child = (UIElement)generator.GenerateNext(out var newlyRealized);
                    if (newlyRealized || !InternalChildren.Contains(child))
                    {
                        if (childIndex >= InternalChildren.Count) AddInternalChild(child);
                        else InsertInternalChild(childIndex, child);
                        generator.PrepareItemContainer(child);
                    }
                    child.Measure(new Size(next.CardWidth, next.RowHeight - next.Gap));
                }
            }
        }
        ScrollOwner?.InvalidateScrollInfo();
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var generator = ItemContainerGenerator;
        for (var child = 0; child < InternalChildren.Count; child++)
        {
            var index = generator.IndexFromGeneratorPosition(new GeneratorPosition(child, 0));
            InternalChildren[child].Arrange(new Rect(index % _layout.Columns * (_layout.CardWidth + _layout.Gap),
                index / _layout.Columns * _layout.RowHeight - VerticalOffset, _layout.CardWidth, _layout.RowHeight - _layout.Gap));
        }
        return finalSize;
    }

    protected override void OnItemsChanged(object sender, ItemsChangedEventArgs args)
    {
        base.OnItemsChanged(sender, args);
        if (args.Action is System.Collections.Specialized.NotifyCollectionChangedAction.Remove or
            System.Collections.Specialized.NotifyCollectionChangedAction.Replace or System.Collections.Specialized.NotifyCollectionChangedAction.Move)
            RemoveInternalChildRange(Math.Max(0, args.Position.Index), args.ItemUICount);
        InvalidateMeasure();
    }

    protected override void BringIndexIntoView(int index)
    {
        if (_layout.Columns == 0) return;
        var top = index / _layout.Columns * _layout.RowHeight;
        if (top < VerticalOffset) SetVerticalOffset(top);
        else if (top + _layout.RowHeight > VerticalOffset + ViewportHeight) SetVerticalOffset(top + _layout.RowHeight - ViewportHeight);
    }
    public Rect MakeVisible(Visual visual, Rect rectangle)
    {
        DependencyObject? child = visual;
        while (child is not null && VisualTreeHelper.GetParent(child) != this) child = VisualTreeHelper.GetParent(child);
        if (child is UIElement element)
        {
            var index = ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(InternalChildren.IndexOf(element), 0));
            if (index >= 0) BringIndexIntoView(index);
        }
        return rectangle;
    }
    public void SetVerticalOffset(double offset)
    {
        var next = Math.Clamp(double.IsNaN(offset) ? 0 : offset, 0, Math.Max(0, ExtentHeight - ViewportHeight));
        if (Math.Abs(next - VerticalOffset) < .01) return;
        VerticalOffset = next; InvalidateMeasure(); ScrollOwner?.InvalidateScrollInfo();
    }
    public void SetHorizontalOffset(double offset) { }
    public void LineUp() => SetVerticalOffset(VerticalOffset - 40);
    public void LineDown() => SetVerticalOffset(VerticalOffset + 40);
    public void MouseWheelUp() => SetVerticalOffset(VerticalOffset - 120);
    public void MouseWheelDown() => SetVerticalOffset(VerticalOffset + 120);
    public void PageUp() => SetVerticalOffset(VerticalOffset - ViewportHeight);
    public void PageDown() => SetVerticalOffset(VerticalOffset + ViewportHeight);
    public void LineLeft() { }
    public void LineRight() { }
    public void MouseWheelLeft() { }
    public void MouseWheelRight() { }
    public void PageLeft() { }
    public void PageRight() { }
}
