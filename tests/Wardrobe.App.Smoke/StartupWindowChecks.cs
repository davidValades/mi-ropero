using System.IO;
using System.Windows;
using System.Windows.Controls;
using Wardrobe.App;
using Wardrobe.Persistence;

internal static partial class Program
{
    private static void RunStartupWindowChecks()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-startup-window-").FullName;
        var photos = Path.Combine(root, "photos"); Directory.CreateDirectory(photos);
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        TodayView Factory(WardrobeStore s, string p, TimeProvider c) => throw new InvalidOperationException("Navigation choice during startup was ignored");
        using var reviewLock = new FileStream(Path.Combine(photos, "studio-review.md"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);
        var window = new MainWindow(root, Path.Combine(root, "secure"), TimeProvider.System, Factory) { Left = -10000, Top = -10000 };
        window.Show();
        Require(window.IsVisible && !window.IsCatalogReady && !((Button)window.FindName("NewItemButton")).IsEnabled,
            "Actual shell draws before storage is ready and does not permit early writes");
        ((Button)window.FindName("SideNavArmarioButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
        Require(window.IsCatalogReady && ((FrameworkElement)window.FindName("GalleryPage")).IsVisible &&
            ((FrameworkElement)window.FindName("RetryStartupButton")).Visibility == Visibility.Collapsed &&
            !((TextBlock)window.FindName("CatalogSummary")).Text.Contains("No se pudo"),
            "An unavailable photo-review note never misreports a ready catalogue or blocks the requested navigation");
        window.Close();
        var abandoned = new MainWindow(root, Path.Combine(root, "secure"), TimeProvider.System, Factory) { Left = -10000, Top = -10000 };
        abandoned.Show(); abandoned.Close(); Pump();
        Require(!abandoned.IsCatalogReady, "Closing immediately after first drawing does not restart initialization afterwards");
        app.Shutdown();
    }
}
