using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace Wardrobe.App;

public enum AnimatedIconKind { Today, Wardrobe, Outfits, Statistics, Refresh, Settings }

/// <summary>Small native vectors whose nearest button owns interaction, never layout or navigation.</summary>
public sealed class AnimatedIcon : UserControl
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(AnimatedIconKind), typeof(AnimatedIcon),
        new PropertyMetadata(AnimatedIconKind.Today, (d, _) => ((AnimatedIcon)d).BuildVector()));

    public AnimatedIconKind Kind
    {
        get => (AnimatedIconKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    private readonly List<(Animatable Target, DependencyProperty Property, double Baseline, double Peak)> _motions = [];
    private ButtonBase? _host;
    private int _generation;

    public AnimatedIcon()
    {
        Width = 24;
        Height = 24;
        Focusable = false;
        IsHitTestVisible = false;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        BuildVector();
    }

    private void BuildVector()
    {
        Reset();
        _motions.Clear();
        var canvas = new Canvas { Width = 24, Height = 24 };
        Content = new Viewbox { Child = canvas };
        switch (Kind)
        {
            case AnimatedIconKind.Today:
                var sun = Add("M12,7 A5,5 0 1 1 11.99,7 M12,2 L12,4 M12,20 L12,22 M2,12 L4,12 M20,12 L22,12 M5,5 L6.5,6.5 M17.5,17.5 L19,19 M5,19 L6.5,17.5 M17.5,6.5 L19,5");
                Rotate(sun, 18);
                break;
            case AnimatedIconKind.Wardrobe:
                Add("M4,3 L20,3 L20,21 L4,21 Z M12,3 L12,21");
                var door = Add("M5,4 L11,4 L11,20 L5,20 Z M9,11 L9,13");
                var hinge = new ScaleTransform(1, 1, 5, 12);
                door.RenderTransform = hinge;
                _motions.Add((hinge, ScaleTransform.ScaleXProperty, 1, .7));
                break;
            case AnimatedIconKind.Outfits:
                Add("M7,4 L9,3 L15,3 L17,4 L21,8 L18,11 L16,9 L16,21 L8,21 L8,9 L6,11 L3,8 Z");
                var slide = new TranslateTransform();
                canvas.RenderTransform = slide;
                _motions.Add((slide, TranslateTransform.XProperty, 0, 2));
                break;
            case AnimatedIconKind.Statistics:
                Add("M3,21 L22,21");
                foreach (var (x, y) in new[] { (6, 13), (12, 5), (18, 9) })
                {
                    var bar = Add($"M{x},20 L{x},{y}");
                    var grow = new ScaleTransform(1, 1, x, 20);
                    bar.RenderTransform = grow;
                    _motions.Add((grow, ScaleTransform.ScaleYProperty, 1, 1.15));
                }
                break;
            case AnimatedIconKind.Refresh:
                var refresh = Add("M20,9 A8,8 0 1 0 20,16 M20,3 L20,9 L14,9");
                Rotate(refresh, 180);
                break;
            case AnimatedIconKind.Settings:
                var gear = Add("M10,3 L14,3 L15,6 L18,6 L20,9 L18,12 L20,15 L18,18 L15,18 L14,21 L10,21 L9,18 L6,18 L4,15 L6,12 L4,9 L6,6 L9,6 Z M12,8 A4,4 0 1 1 11.99,8");
                Rotate(gear, 14);
                break;
        }

        Path Add(string data)
        {
            var path = new Path { Data = Geometry.Parse(data), StrokeThickness = 1.7,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round };
            path.SetBinding(Shape.StrokeProperty, new Binding(nameof(Foreground)) { Source = this });
            canvas.Children.Add(path);
            return path;
        }

        void Rotate(UIElement element, double angle)
        {
            var rotate = new RotateTransform(0, 12, 12);
            // A group keeps room for future vector-specific transforms without moving the label.
            element.RenderTransform = new TransformGroup { Children = { rotate } };
            _motions.Add((rotate, RotateTransform.AngleProperty, 0, angle));
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Detach();
        for (DependencyObject? ancestor = VisualTreeHelper.GetParent(this); ancestor is not null;
             ancestor = VisualTreeHelper.GetParent(ancestor))
        {
            if (ancestor is not ButtonBase button) continue;
            _host = button;
            button.MouseEnter += OnInteraction;
            button.MouseLeave += OnReset;
            button.GotKeyboardFocus += OnInteraction;
            button.LostKeyboardFocus += OnReset;
            button.PreviewMouseLeftButtonDown += OnInteraction;
            button.PreviewKeyDown += OnKeyDown;
            button.IsEnabledChanged += OnEnabledChanged;
            SystemParameters.StaticPropertyChanged += OnSystemPreferenceChanged;
            break;
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => Detach();
    private void OnInteraction(object sender, RoutedEventArgs e) => Play();
    private void OnReset(object sender, RoutedEventArgs e) => Reset();
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Space) Play();
    }
    private void OnEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_host?.IsEnabled != true) Reset();
    }
    private void OnSystemPreferenceChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation) && !SystemParameters.ClientAreaAnimation)
            Dispatcher.Invoke(Reset);
    }

    private void Play()
    {
        Reset();
        if (!IsLoaded || _host?.IsEnabled != true || !SystemParameters.ClientAreaAnimation) return;
        var generation = _generation;
        foreach (var (target, property, rest, peak) in _motions)
        {
            // 150ms out + 150ms back. No held clocks, forever repeats or layout animation.
            var animation = new DoubleAnimation(rest, peak, TimeSpan.FromMilliseconds(150))
            {
                AutoReverse = true, FillBehavior = FillBehavior.Stop,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            animation.Completed += (_, _) => { if (_generation == generation) Reset(); };
            target.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
        }
    }

    private void Reset()
    {
        _generation++;
        foreach (var (target, property, rest, _) in _motions)
        {
            target.BeginAnimation(property, null);
            target.SetValue(property, rest);
        }
    }

    private void Detach()
    {
        Reset();
        if (_host is not { } button) return;
        button.MouseEnter -= OnInteraction;
        button.MouseLeave -= OnReset;
        button.GotKeyboardFocus -= OnInteraction;
        button.LostKeyboardFocus -= OnReset;
        button.PreviewMouseLeftButtonDown -= OnInteraction;
        button.PreviewKeyDown -= OnKeyDown;
        button.IsEnabledChanged -= OnEnabledChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemPreferenceChanged;
        _host = null;
    }
}
