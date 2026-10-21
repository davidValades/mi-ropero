using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wardrobe.App;

internal static partial class Program
{
    private static void RunAsyncPhotoChecks()
    {
        var app = new Wardrobe.App.App { ShutdownMode = ShutdownMode.OnExplicitShutdown }; app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        BitmapImage Image(byte color)
        {
            var source = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Bgra32, null, new byte[] { color, 0, 0, 255 }, 4);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(source));
            using var bytes = new MemoryStream(); encoder.Save(bytes); bytes.Position = 0;
            var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = bytes; image.EndInit(); image.Freeze(); return image;
        }
        var a = Image(10); var b = Image(240);
        // Complete on this dispatcher: the captured continuation is run or posted before SetResult returns.
        var first = new TaskCompletionSource<BitmapImage>();
        var firstRequested = false;
        var photo = new AsyncPhoto((path, width, ct) =>
        {
            if (path == "A") { firstRequested = true; return first.Task; } // deliberately ignores cancellation
            return Task.FromResult(b);
        }) { PhotoPath = "A", Width = 160, Height = 200 };
        var window = new Window { Content = photo, Left = -10000, Top = -10000 }; window.Show(); Pump();
        Require(firstRequested && photo.Source is null, "Photo A request is in flight before the recycled card changes");
        photo.PhotoPath = "B"; Pump();
        Require(ReferenceEquals(photo.Source, b), "Recycled card immediately shows completed photo B");
        first.SetResult(a); Pump();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        Require(ReferenceEquals(photo.Source, b), "Late A completion cannot overwrite B even when the loader ignores cancellation");
        window.Content = null; Pump(); Require(photo.Source is null, "Unloaded card releases its displayed bitmap");
        window.Close(); app.Shutdown();
    }
}
