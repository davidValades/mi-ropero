using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wardrobe.App;

internal static partial class Program
{
    private static void RunPhotoBatchChecks()
    {
        var app = CreateSmokeApplication();
        BitmapImage Bitmap()
        {
            var pixels = Enumerable.Range(0, 20).SelectMany(_ => new byte[] { 10, 20, 30, 255 }).ToArray();
            var source = BitmapSource.Create(4, 5, 96, 96, PixelFormats.Bgra32, null, pixels, 16);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(source));
            using var stream = new MemoryStream(); encoder.Save(stream); stream.Position = 0;
            var result = new BitmapImage(); result.BeginInit(); result.CacheOption = BitmapCacheOption.OnLoad;
            result.StreamSource = stream; result.EndInit(); result.Freeze(); return result;
        }
        var bitmap = Bitmap();
        var first = new TaskCompletionSource<BitmapImage>();
        var last = new TaskCompletionSource<BitmapImage>();
        var a = new AsyncPhoto((_, _, _) => first.Task) { Width = 160, Height = 200, PhotoPath = "first" };
        var b = new AsyncPhoto((_, _, _) => last.Task) { Width = 160, Height = 200, PhotoPath = "last" };
        var body = new StackPanel(); body.Children.Add(new TextBlock { Text = "Dos prendas" });
        var strip = new StackPanel { Orientation = Orientation.Horizontal }; strip.Children.Add(a); strip.Children.Add(b); body.Children.Add(strip);
        var surface = new PhotoBatch();
        surface.Child = body;
        var window = new Window { Content = surface, WindowStartupLocation = WindowStartupLocation.Manual, Left = -10000, Top = -10000, Width = 520, Height = 440 };
        void Flush() { Pump(); Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { })); }
        window.Show(); Flush();
        Require(body.Opacity == 0 && a.IsVisible && b.IsVisible, "AllPhotosWaitBehindOneSkeleton: structure stays hidden while real images continue loading");
        var firstBounds = strip.TransformToAncestor(surface).TransformBounds(System.Windows.Controls.Primitives.LayoutInformation.GetLayoutSlot(a));
        Require(surface.SkeletonBounds.Contains(firstBounds) && firstBounds.Width == 160 && firstBounds.Height == 200,
            "SkeletonUsesFinalPhotoGeometry: placeholders occupy the actual 4:5 photo slots");
        var before = body.RenderSize;
        first.SetResult(bitmap); Flush();
        Require(a.Source is not null && b.Source is null && body.Opacity == 0,
            "AllPhotosWaitBehindOneSkeleton: first completion must not reveal any content");
        last.SetResult(bitmap); Flush();
        Require(a.Source is not null && b.Source is not null && body.Opacity == 1,
            "AllPhotosWaitBehindOneSkeleton: final completion reveals the entire view atomically");
        Require(body.RenderSize == before && a.TransformToAncestor(surface).TransformBounds(new Rect(a.RenderSize)) == firstBounds,
            "SkeletonUsesFinalPhotoGeometry: reveal does not move or resize the real layout");
        Console.WriteLine("PASS: SkeletonUsesFinalPhotoGeometry");
        Console.WriteLine("PASS: AllPhotosWaitBehindOneSkeleton");

        var failed = new TaskCompletionSource<BitmapImage>();
        b.PhotoPath = "broken";
        var errorPhoto = new AsyncPhoto((_, _, _) => failed.Task) { Width = 100, Height = 125, PhotoPath = "broken" };
        strip.Children.Remove(b); strip.Children.Add(errorPhoto); Flush();
        Require(body.Opacity == 0, "FailedPhotoSettlesWithoutBlockingTheBatch: replacement waits for its own completion");
        failed.SetException(new IOException("Controlled missing photo")); Flush();
        Require(body.Opacity == 1 && a.Source is not null && errorPhoto.Source is null,
            "FailedPhotoSettlesWithoutBlockingTheBatch: settled error reveals the remaining content instead of an infinite skeleton");
        Console.WriteLine("PASS: FailedPhotoSettlesWithoutBlockingTheBatch");

        var replacement = new AsyncPhoto((_, _, _) => Task.FromResult(bitmap)) { PhotoPath = "cached", Width = 160, Height = 200 };
        strip.Children.Add(replacement); Flush();
        Require(body.Opacity == 1 && replacement.Source is not null, "CachedPhotosRevealWithoutAnArtificialDelay");
        Console.WriteLine("PASS: CachedPhotosRevealWithoutAnArtificialDelay");

        using var oldPreparation = PhotoBatch.Prepare(surface);
        Flush(); Require(body.Opacity == 0, "LatestPreparationOwnsTheSkeleton: path validation keeps the skeleton in place");
        var newPreparation = PhotoBatch.Prepare(surface);
        oldPreparation.Dispose(); Flush();
        Require(body.Opacity == 0, "LatestPreparationOwnsTheSkeleton: finishing an old operation cannot reveal the new view");
        newPreparation.Dispose(); Flush();
        Require(body.Opacity == 1, "LatestPreparationOwnsTheSkeleton: only the current operation releases the view");
        Console.WriteLine("PASS: LatestPreparationOwnsTheSkeleton");

        var stale = new TaskCompletionSource<BitmapImage>();
        var current = new TaskCompletionSource<BitmapImage>();
        var raced = new AsyncPhoto((path, _, _) => path == "stale" ? stale.Task : current.Task) { Width = 160, Height = 200, PhotoPath = "stale" };
        strip.Children.Clear(); strip.Children.Add(raced); Flush();
        raced.PhotoPath = "current"; Flush(); stale.SetResult(bitmap); Flush();
        Require(body.Opacity == 0 && raced.Source is null, "StalePhotoDoesNotReleaseTheNewBatch");
        current.SetResult(bitmap); Flush(); Require(body.Opacity == 1 && raced.Source is not null, "StalePhotoDoesNotReleaseTheNewBatch: current completion releases it");
        Console.WriteLine("PASS: StalePhotoDoesNotReleaseTheNewBatch");

        var offscreen = new TaskCompletionSource<BitmapImage>();
        var below = new AsyncPhoto((_, _, _) => offscreen.Task) { Width = 160, Height = 200, PhotoPath = "below" };
        var longBody = new StackPanel();
        longBody.Children.Add(new AsyncPhoto((_, _, _) => Task.FromResult(bitmap)) { Width = 160, Height = 200, PhotoPath = "top" });
        longBody.Children.Add(new Border { Height = 700 }); longBody.Children.Add(below);
        var scroll = new ScrollViewer { Content = longBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        surface.Child = scroll; Flush();
        Require(scroll.Opacity == 1, "OffscreenPhotosDoNotBlockTheVisibleBatch: offscreen lazy work does not deadlock the screen");
        scroll.ScrollToBottom(); Flush();
        Require(scroll.Opacity == 0, "OffscreenPhotosDoNotBlockTheVisibleBatch: newly visible photos wait together");
        offscreen.SetResult(bitmap); Flush();
        Require(scroll.Opacity == 1 && below.Source is not null, "OffscreenPhotosDoNotBlockTheVisibleBatch: last visible completion releases the scrolled view");
        Console.WriteLine("PASS: OffscreenPhotosDoNotBlockTheVisibleBatch");

        var partial = new TaskCompletionSource<BitmapImage>();
        var partialPhoto = new AsyncPhoto((_, _, _) => partial.Task) { Width = 160, Height = 200, PhotoPath = "partial" };
        longBody.Children.Clear(); scroll.ScrollToTop();
        longBody.Children.Add(new Border { Height = 350 }); longBody.Children.Add(partialPhoto); Flush();
        Require(scroll.Opacity == 0, "PartiallyVisiblePhotoJoinsTheBatch: a frame crossing the bottom edge must not appear late");
        partial.SetResult(bitmap); Flush();
        Require(scroll.Opacity == 1 && partialPhoto.Source is not null, "PartiallyVisiblePhotoJoinsTheBatch: reveal waits for the partially visible photo too");
        Console.WriteLine("PASS: PartiallyVisiblePhotoJoinsTheBatch");
        window.Close(); app.Shutdown();
    }
}
