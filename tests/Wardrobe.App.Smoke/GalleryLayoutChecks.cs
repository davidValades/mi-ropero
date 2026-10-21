using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wardrobe.App;

internal static partial class Program
{
    private static void RunGalleryLayoutChecks()
    {
        foreach (var (width, columns) in new[] { (740d, 4), (950d, 5), (1160d, 6) })
        {
            var layout = GalleryLayout.Calculate(width, GalleryDensity.Medium);
            Require(layout.Columns == columns && layout.CardWidth * columns + layout.Gap * (columns - 1) <= width + .1,
                $"Gallery fits {columns} columns into {width} logical pixels");
        }
        Require(GalleryLayout.Calculate(300, GalleryDensity.Large).Columns == 1 &&
            GalleryLayout.Calculate(1000, GalleryDensity.Small).Columns > GalleryLayout.Calculate(1000, GalleryDensity.Large).Columns,
            "Density adapts without horizontal overflow");
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        var list = new ListBox { ItemsSource = Enumerable.Range(0, 1000).ToArray() };
        list.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingGalleryPanel)));
        ScrollViewer.SetCanContentScroll(list, true);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(TextBlock)) };
        var window = new Window { Content = list, Width = 1000, MinWidth = 1000, Height = 700, MinHeight = 700, Left = -10000, Top = -10000 };
        window.Show(); window.Width = 1000; window.Height = 700; Pump();
        var panel = Descendants<VirtualizingGalleryPanel>(list).Single();
        Console.WriteLine($"Gallery viewport {panel.ViewportWidth}x{panel.ViewportHeight}; columns {panel.Columns}; realized {panel.Children.Count}; extent {panel.ExtentHeight}");
        Require(panel.Columns >= 4 && panel.Children.Count < 40, "Large catalogue realizes only visible gallery rows and overscan");
        list.SelectedIndex = 650; list.ScrollIntoView(list.SelectedItem); Pump();
        Require(list.ItemContainerGenerator.ContainerFromIndex(650) is ListBoxItem && panel.VerticalOffset > 0 && panel.Children.Count < 40,
            "Far selection scrolls and recycles a bounded number of containers");
        var anchor = panel.FirstVisibleIndex;
        window.MinWidth = 800; window.Width = 800; Pump();
        Require(list.SelectedIndex == 650 && Math.Abs(panel.FirstVisibleIndex - anchor) < 6 && panel.Children.Count < 40,
            "Resize preserves selected identity and first visible garment neighborhood");
        panel.SetVerticalOffset(0); Pump();
        Console.WriteLine($"Scroll back: offset {panel.VerticalOffset}; first {panel.FirstVisibleIndex}; realized {panel.Children.Count}; selected container {list.ItemContainerGenerator.ContainerFromIndex(650) is not null}");
        Console.WriteLine(string.Join(",", panel.Children.OfType<ListBoxItem>().Select(c => c.Content)));
        Require(list.ItemContainerGenerator.ContainerFromIndex(650) is null && panel.Children.Count < 40,
            "Offscreen containers are released instead of retaining the entire catalogue");
        window.Close(); app.Shutdown();
        Console.WriteLine("PASS: Adaptive virtualized gallery checks.");
    }
}
