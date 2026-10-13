using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Wardrobe.App;

public enum UiMotionKind
{
    PanelReveal,
    Modal,
    Card,
    ContentSwap
}

public static class UiMotion
{
    private static readonly Duration QuickDuration = new(TimeSpan.FromMilliseconds(140));
    private static readonly Duration ModalDuration = new(TimeSpan.FromMilliseconds(180));

    public static bool IsEnabled => SystemParameters.ClientAreaAnimation;

    public static void Show(FrameworkElement element, UiMotionKind kind)
    {
        element.Visibility = Visibility.Visible;
        var translateTransform = EnsureTransform(element);
        translateTransform.Y = IsEnabled ? OffsetFor(kind) : 0;
        element.Opacity = IsEnabled ? 0 : 1;
        if (!IsEnabled) return;

        var storyboard = new Storyboard();
        var duration = DurationFor(kind);
        storyboard.Children.Add(new DoubleAnimation(0, 1, duration));
        Storyboard.SetTarget(storyboard.Children[0], element);
        Storyboard.SetTargetProperty(storyboard.Children[0], new PropertyPath(UIElement.OpacityProperty));

        var translate = new DoubleAnimation(OffsetFor(kind), 0, duration);
        Storyboard.SetTarget(translate, translateTransform);
        Storyboard.SetTargetProperty(translate, new PropertyPath(TranslateTransform.YProperty));
        storyboard.Children.Add(translate);
        storyboard.Begin();
    }

    public static void Hide(FrameworkElement element, UiMotionKind kind, Action? afterHidden = null)
    {
        if (!IsEnabled)
        {
            HideImmediately(element, afterHidden);
            return;
        }

        var storyboard = new Storyboard();
        var duration = DurationFor(kind);
        var translateTransform = EnsureTransform(element);
        var opacity = new DoubleAnimation(element.Opacity, 0, duration);
        Storyboard.SetTarget(opacity, element);
        Storyboard.SetTargetProperty(opacity, new PropertyPath(UIElement.OpacityProperty));
        storyboard.Children.Add(opacity);

        var translate = new DoubleAnimation(0, OffsetFor(kind), duration);
        Storyboard.SetTarget(translate, translateTransform);
        Storyboard.SetTargetProperty(translate, new PropertyPath(TranslateTransform.YProperty));
        storyboard.Children.Add(translate);
        storyboard.Completed += (_, _) => HideImmediately(element, afterHidden);
        storyboard.Begin();
    }

    private static void HideImmediately(FrameworkElement element, Action? afterHidden)
    {
        element.Opacity = 1;
        EnsureTransform(element).Y = 0;
        element.Visibility = Visibility.Collapsed;
        afterHidden?.Invoke();
    }

    private static TranslateTransform EnsureTransform(FrameworkElement element)
    {
        if (element.RenderTransform is TransformGroup { Children.Count: > 0 } group && group.Children[0] is TranslateTransform existing)
            return existing;

        var transformGroup = new TransformGroup();
        transformGroup.Children.Add(new TranslateTransform());
        if (element.RenderTransform is not null && !element.RenderTransform.Value.IsIdentity)
            transformGroup.Children.Add(element.RenderTransform);
        element.RenderTransform = transformGroup;
        return (TranslateTransform)transformGroup.Children[0];
    }

    private static Duration DurationFor(UiMotionKind kind) => kind == UiMotionKind.Modal ? ModalDuration : QuickDuration;

    private static double OffsetFor(UiMotionKind kind) => kind switch
    {
        UiMotionKind.Modal => 12,
        UiMotionKind.PanelReveal => 8,
        UiMotionKind.Card => 6,
        _ => 4
    };
}
