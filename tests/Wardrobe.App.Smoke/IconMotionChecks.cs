using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

internal static partial class Program
{
    // No MainWindow, catalog, photos, filesystem writes or application startup services.
    private static void RunIconMotionChecks()
    {
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.InitializeComponent();
        try
        {
            var type = typeof(Wardrobe.App.UiMotion).Assembly.GetType("Wardrobe.App.AnimatedIcon");
            Require(type is not null, "IconMotion_NativeReusableIconExists");
            Console.WriteLine("SystemParameters.ClientAreaAnimation=" + SystemParameters.ClientAreaAnimation);
            if (!SystemParameters.ClientAreaAnimation)
                Console.WriteLine("LIMITATION: System motion disabled; actual animated trajectories are not exercised.");
            foreach (var kind in new[] { "Today", "Wardrobe", "Outfits", "Statistics", "Refresh", "Settings" })
                CheckIconMotion(type!, kind);
            CheckSettingsExpander(type!);
            Console.WriteLine("PASS: Synthetic native icon motion checks.");
        }
        finally { app.Shutdown(); }
    }

    private static void CheckIconMotion(Type type, string kind)
    {
        var icon = (FrameworkElement)Activator.CreateInstance(type)!;
        var kindProperty = type.GetProperty("Kind", BindingFlags.Public | BindingFlags.Instance)!;
        Require(kindProperty is not null, "IconMotion_KindIsConfigurable");
        kindProperty!.SetValue(icon, kindProperty.PropertyType == typeof(string)
            ? kind : Enum.Parse(kindProperty.PropertyType, kind));
        var label = new TextBlock { Text = "Synthetic navigation" };
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(icon);
        content.Children.Add(label);
        var button = new Button { Content = content };
        var clicks = 0;
        button.Click += (_, _) => clicks++;
        var buttonTransform = button.RenderTransform;
        var labelTransform = label.RenderTransform;
        var window = new Window { Content = button, Width = 240, Height = 100, ShowInTaskbar = false,
            WindowStyle = WindowStyle.None, Left = -10000, Top = -10000 };
        try
        {
            window.Show();
            Pump();
            Require(Descendants(icon).OfType<System.Windows.Shapes.Shape>().Any(),
                "IconMotion_" + kind + "_UsesNativeVectors");
            Hover();
            Require(HasIconAnimation(icon) == SystemParameters.ClientAreaAnimation,
                "IconMotion_" + kind + "_ParentHoverRespectsSystemPreference");
            Require(ReferenceEquals(button.RenderTransform, buttonTransform) &&
                ReferenceEquals(label.RenderTransform, labelTransform) && button.Opacity == 1 && label.Opacity == 1,
                "IconMotion_" + kind + "_LeavesButtonAndTextStatic");
            if (SystemParameters.ClientAreaAnimation)
            {
                AdvanceIconClock(110);
                Require(ApprovedTransformMoved(icon, kind),
                    "IconMotion_" + kind + "_ApprovedTrajectoryMoves");
                AdvanceIconClock(100);
                Require(HasIconAnimation(icon), "IconMotion_" + kind + "_MotionLastsAtLeast200ms");
                AdvanceIconClock(140);
            }
            else AdvanceIconClock(350);
            Require(!HasIconAnimation(icon), "IconMotion_" + kind + "_HoverFinishesWithin400ms");

            button.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, null, button)
                { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
            Require(HasIconAnimation(icon) == SystemParameters.ClientAreaAnimation,
                "IconMotion_" + kind + "_KeyboardFocusAnimatesIcon");
            button.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, button, null)
                { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Require(!HasIconAnimation(icon) && IconTransformsAreIdentity(icon),
                "IconMotion_" + kind + "_FocusLossResets");
            Hover();
            button.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
            Require(!HasIconAnimation(icon) && IconTransformsAreIdentity(icon),
                "IconMotion_" + kind + "_ParentLeaveResets");
            Settle();
            button.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent });
            Require(HasIconAnimation(icon) == SystemParameters.ClientAreaAnimation,
                "IconMotion_" + kind + "_PressAnimatesIcon");
            Require(clicks == 0, "IconMotion_" + kind + "_InteractionDoesNotInvokeNavigation");
            button.IsEnabled = false;
            Hover();
            Require(!HasIconAnimation(icon), "IconMotion_" + kind + "_DisabledIsStatic");
            button.IsEnabled = true;
            foreach (var key in new[] { Key.Enter, Key.Space })
            {
                button.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                Require(HasIconAnimation(icon) == SystemParameters.ClientAreaAnimation,
                    "IconMotion_" + kind + "_KeyboardPress_" + key);
            }
            for (var i = 0; i < 12; i++) Hover();
            Settle();
            Require(!HasIconAnimation(icon) && IconTransformsAreIdentity(icon),
                "IconMotion_" + kind + "_RepeatedHoverReturnsToRest");
            Hover();
            content.Children.Remove(icon);
            Pump();
            Require(!HasIconAnimation(icon) && IconTransformsAreIdentity(icon),
                "IconMotion_" + kind + "_UnloadRemovesMotion");
            content.Children.Insert(0, icon);
            Pump();
            Hover();
            Require(HasIconAnimation(icon) == SystemParameters.ClientAreaAnimation,
                "IconMotion_" + kind + "_ReloadReattachesParentInteraction");
            Settle();
            button.Content = "Favoritos (3)";
            Pump();
            Hover();
            Require(Equals(button.Content, "Favoritos (3)") && !HasIconAnimation(icon),
                "IconMotion_" + kind + "_DynamicContentReplacementIsPreserved");
        }
        finally { window.Close(); Pump(); }

        void Hover() => button.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0)
            { RoutedEvent = UIElement.MouseEnterEvent });
    }

    private static void CheckSettingsExpander(Type type)
    {
        var icon = (FrameworkElement)Activator.CreateInstance(type)!;
        var property = type.GetProperty("Kind")!;
        property.SetValue(icon, Enum.Parse(property.PropertyType, "Settings"));
        var expander = new Expander { Header = icon, Content = new TextBlock { Text = "Synthetic settings" } };
        var window = new Window { Content = expander, Width = 240, Height = 100,
            ShowInTaskbar = false, Left = -10000, Top = -10000 };
        try
        {
            window.Show(); Pump();
            var toggle = Descendants(expander).OfType<ToggleButton>().First();
            toggle.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
            Require(HasIconAnimation(icon) == SystemParameters.ClientAreaAnimation,
                "IconMotion_Settings_ExpanderHeaderUsesParentToggle");
            Require(!expander.IsExpanded, "IconMotion_Settings_HoverPreservesExpansionState");
        }
        finally { window.Close(); Pump(); }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    private static bool HasIconAnimation(FrameworkElement icon) => Descendants(icon)
        .OfType<UIElement>().Any(element =>
            DependencyPropertyHelper.GetValueSource(element, UIElement.OpacityProperty).IsAnimated ||
            IconTransformTree(element.RenderTransform).Any(transform => transform.HasAnimatedProperties));

    private static bool IconTransformsAreIdentity(FrameworkElement icon) => Descendants(icon)
        .OfType<UIElement>().All(element =>
            IconTransformTree(element.RenderTransform).All(transform => transform.Value.IsIdentity));

    private static IEnumerable<Transform> IconTransformTree(Transform transform)
    {
        yield return transform;
        if (transform is TransformGroup group)
            foreach (var child in group.Children)
                foreach (var nested in IconTransformTree(child)) yield return nested;
    }

    private static bool ApprovedTransformMoved(FrameworkElement icon, string kind)
    {
        var transforms = Descendants(icon).OfType<UIElement>()
            .SelectMany(element => IconTransformTree(element.RenderTransform)).ToArray();
        return kind switch
        {
            "Today" => transforms.OfType<RotateTransform>().Any(t => t.Angle > 0 && t.Angle <= 20),
            "Wardrobe" => transforms.OfType<ScaleTransform>().Any(t => t.ScaleX < 1 && t.ScaleY == 1),
            "Outfits" => transforms.OfType<TranslateTransform>().Any(t => t.X > 0 && t.Y == 0),
            "Statistics" => transforms.OfType<ScaleTransform>().Count(t => t.ScaleY > 1 && t.ScaleX == 1) == 3,
            "Refresh" => transforms.OfType<RotateTransform>().Any(t => t.Angle > 20 && t.Angle <= 180),
            "Settings" => transforms.OfType<RotateTransform>().Any(t => t.Angle > 0 && t.Angle <= 15),
            _ => false
        };
    }

    private static void Settle()
        => AdvanceIconClock(450);

    private static void AdvanceIconClock(int milliseconds)
    {
        var watch = Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < milliseconds) { Pump(); Thread.Sleep(5); }
        Pump();
    }
}
