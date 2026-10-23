using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Wardrobe.App;

/// <summary>
/// Keeps the real layout and image requests alive behind one skeleton. A view is
/// revealed in a single render only after every photo in its viewport has settled.
/// </summary>
public sealed class PhotoBatch : Decorator
{
    private static readonly DependencyPropertyKey IsLoadingPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(IsLoading), typeof(bool), typeof(PhotoBatch), new PropertyMetadata(true));
    public static readonly DependencyProperty IsLoadingProperty = IsLoadingPropertyKey.DependencyProperty;
    public bool IsLoading => (bool)GetValue(IsLoadingProperty);
    internal static readonly RoutedEvent StateChangedEvent = EventManager.RegisterRoutedEvent(
        "PhotoStateChanged", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(PhotoBatch));
    private static readonly DependencyProperty PreparationsProperty = DependencyProperty.RegisterAttached(
        "Preparations", typeof(object), typeof(PhotoBatch), new PropertyMetadata(null, (sender, _) => Notify((UIElement)sender)));
    private DispatcherOperation? _refresh;
    private UIElement? _hiddenChild;
    private double _opacity;
    private bool _hitTest;
    private readonly List<Rect> _slots = [];
    internal IReadOnlyList<Rect> SkeletonBounds => _slots;

    public PhotoBatch()
    {
        ClipToBounds = true;
        Loaded += (_, _) => { LayoutUpdated += LayoutChanged; QueueRefresh(); };
        Unloaded += (_, _) => { LayoutUpdated -= LayoutChanged; _refresh?.Abort(); _refresh = null; RestoreChild(); };
        AddHandler(StateChangedEvent, new RoutedEventHandler((_, _) => QueueRefresh()));
    }

    internal static void Notify(UIElement element) => element.RaiseEvent(new RoutedEventArgs(StateChangedEvent));

    // Covers path validation as well as bitmap decoding. A stale/hidden operation
    // cannot hold another view: the count lives on its own visual subtree.
    internal static IDisposable Prepare(UIElement owner)
    {
        var preparation = new Preparation(owner);
        owner.SetValue(PreparationsProperty, preparation);
        return preparation;
    }
    private sealed class Preparation(UIElement owner) : IDisposable
    {
        private UIElement? _owner = owner;
        public void Dispose()
        {
            if (_owner is not { } element) return;
            _owner = null;
            if (ReferenceEquals(element.GetValue(PreparationsProperty), this)) element.ClearValue(PreparationsProperty);
        }
    }

    private void LayoutChanged(object? sender, EventArgs e) => QueueRefresh();
    private void QueueRefresh()
    {
        if (!IsLoaded || _refresh is { Status: DispatcherOperationStatus.Pending }) return;
        _refresh = Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(Refresh));
    }
    private void Refresh()
    {
        _refresh = null;
        if (!IsLoaded || Child is null) return;
        var pending = GetValue(PreparationsProperty) is not null;
        var slots = new List<Rect>();
        Inspect(Child, slots, ref pending);
        if (pending)
        {
            if (_hiddenChild != Child)
            {
                RestoreChild(); _hiddenChild = Child;
                _opacity = Child.Opacity; _hitTest = Child.IsHitTestVisible;
                Child.SetCurrentValue(OpacityProperty, 0d);
                Child.SetCurrentValue(IsHitTestVisibleProperty, false);
            }
        }
        else RestoreChild();
        var changed = IsLoading != pending || !_slots.SequenceEqual(slots);
        SetValue(IsLoadingPropertyKey, pending);
        if (!changed) return;
        _slots.Clear(); _slots.AddRange(slots);
        InvalidateVisual();
    }
    private void RestoreChild()
    {
        if (_hiddenChild is not { } child) return;
        _hiddenChild = null;
        child.SetCurrentValue(OpacityProperty, _opacity);
        child.SetCurrentValue(IsHitTestVisibleProperty, _hitTest);
    }
    private void Inspect(DependencyObject node, List<Rect> slots, ref bool pending)
    {
        if (node is UIElement { IsVisible: false }) return;
        if (node is FrameworkElement element)
        {
            if (!DeferredPhotos.WithinViewport(element)) return;
            // Image.RenderSize is 0x0 until Source arrives. Its arranged slot is
            // already the final photo frame, including a uniform 4:5 layout.
            var bounds = element is Image && VisualTreeHelper.GetParent(element) is Visual parent
                ? parent.TransformToAncestor(this).TransformBounds(LayoutInformation.GetLayoutSlot(element))
                : element.TransformToAncestor(this).TransformBounds(new Rect(element.RenderSize));
            if (!bounds.IntersectsWith(new Rect(RenderSize))) return;
            pending |= element.GetValue(PreparationsProperty) is not null;
            if (element is AsyncPhoto photo) pending |= photo.IsLoading || photo.IsPathPending;
            if (element is Image or ButtonBase or TextBoxBase or ComboBox)
            {
                if (bounds.Width > 0 && bounds.Height > 0) slots.Add(bounds);
                // Buttons can contain loading images: still inspect their children.
                if (element is not ButtonBase) return;
            }
            else if (element is TextBlock text && !string.IsNullOrEmpty(text.Text) && bounds.Height > 0)
            {
                var lineHeight = text.FontSize * 1.35;
                for (var y = 0d; y < bounds.Height; y += lineHeight)
                    slots.Add(new Rect(bounds.X, bounds.Y + y + 3, Math.Max(1, bounds.Width), Math.Min(text.FontSize * .7, bounds.Height - y)));
                return;
            }
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Inspect(VisualTreeHelper.GetChild(node, i), slots, ref pending);
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (!IsLoading) return;
        dc.DrawRectangle(TryFindResource("CanvasBrush") as Brush ?? Brushes.WhiteSmoke, null, new Rect(RenderSize));
        var brush = TryFindResource("LineBrush") as Brush ?? Brushes.Gainsboro;
        foreach (var bounds in _slots) dc.DrawRoundedRectangle(brush, null, bounds, 8, 8);
    }
}
