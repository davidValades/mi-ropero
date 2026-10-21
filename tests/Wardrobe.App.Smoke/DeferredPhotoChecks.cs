using System.IO;
using System.Windows;
using System.Windows.Controls;
using Wardrobe.App;
using Wardrobe.Domain;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

internal static partial class Program
{
    private static void RunDeferredPhotoChecks()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-deferred-check-").FullName;
        Directory.CreateDirectory(Path.Combine(root, "D1"));
        using (var image = new Image<Rgba32>(40, 50)) image.SaveAsWebp(Path.Combine(root, "D1", "front.webp"));
        var item = ClothingItem.Create("D1", "Camisa"); item.AddPhoto(new("D1/front.webp", PhotoRole.Front, "front.webp", "front.webp"));
        var row = new ItemRow(item, root, false);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        var body = new StackPanel(); body.Children.Add(new Border { Height = 1500 });
        var tile = new StackPanel { Width = 160, Height = 200 }; body.Children.Add(tile);
        typeof(MainWindow).Assembly.GetType("Wardrobe.App.DeferredPhotos")!.GetMethod("Attach")!.Invoke(null, [tile, row]);
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        var window = new Window { Content = scroll, MinWidth = 500, MinHeight = 500, Left = -10000, Top = -10000 };
        window.Show(); Pump();
        Require(row.PreviewPath is null, "Offscreen strips do not prepare photos just because they are loaded");
        body.Children.Remove(tile); Pump(); body.Children.Add(tile); Pump(); scroll.ScrollToEnd(); Pump();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (row.PreviewPath is null && timer.Elapsed < TimeSpan.FromSeconds(5)) { Pump(); Thread.Sleep(10); }
        Console.WriteLine($"Deferred strip loaded={tile.IsLoaded} visible={tile.IsVisible} bounds={tile.TransformToAncestor(scroll).TransformBounds(new System.Windows.Rect(tile.RenderSize))} viewport={scroll.ActualWidth}x{scroll.ActualHeight} offset={scroll.VerticalOffset} notice={row.PhotoNotice}");
        Require(row.PreviewPath is not null, "Reloaded offscreen strip rearms preparation and loads when scrolled into view");
        window.Close(); app.Shutdown();
    }
}
