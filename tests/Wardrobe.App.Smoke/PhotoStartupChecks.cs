using System.IO;
using System.Reflection;
using System.Diagnostics;
using System.Windows.Media.Imaging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Formats.Webp;
using Wardrobe.App;
using Wardrobe.Domain;

internal static partial class Program
{
    private static void RunDesktopPerformanceBaseline()
    {
        var probeType = typeof(MainWindow).Assembly.GetType("Wardrobe.App.DesktopPerformanceProbe");
        Require(probeType is not null, "Desktop performance probe is available to measure shell and route readiness");

        var root = Directory.CreateTempSubdirectory("wardrobe-desktop-performance-").FullName;
        try
        {
            var photos = Path.Combine(root, "photos");
            Directory.CreateDirectory(photos);
            var items = new List<ClothingItem>();
            using var source = new Image<Rgba32>(2048, 2560, new Rgba32(180, 145, 110));
            for (var index = 0; index < 3; index++)
            {
                var id = $"P{index:000}";
                var itemFolder = Path.Combine(photos, id);
                Directory.CreateDirectory(itemFolder);
                var photo = Path.Combine(itemFolder, "front.webp");
                source.SaveAsWebp(photo);
                var item = ClothingItem.Create(id, "Camiseta");
                item.AddPhoto(new ClothingPhoto($"{id}/front.webp", PhotoRole.Front, "front.webp", "front.webp"));
                items.Add(item);
            }

            var rows = items.Select(item => new ItemRow(item, photos, preparePhotoPresentation: false)).ToArray();
            Require(rows.All(row => row.PreviewPath is null && row.Photos.Count == 0),
                "Unpresented catalogue rows keep large WebP previews deferred");

            var probe = Activator.CreateInstance(probeType!);
            var markShellReady = probeType!.GetMethod("MarkShellReady");
            var beginSection = probeType.GetMethod("BeginSection");
            var endSection = probeType.GetMethod("EndSection");
            var snapshot = probeType.GetMethod("Snapshot");
            Require(markShellReady is not null && beginSection is not null && endSection is not null && snapshot is not null,
                "Desktop performance probe exposes shell and section measurements");

            markShellReady!.Invoke(probe, null);
            foreach (var section in new[] { "Today", "Wardrobe", "Outfits" })
            {
                beginSection!.Invoke(probe, [section]);
                endSection!.Invoke(probe, [section]);
            }
            var result = snapshot!.Invoke(probe, null);
            Require(result is not null, "Desktop performance baseline returns an in-memory snapshot");
            Console.WriteLine("PASS: Desktop performance probe records shell and Today/Armario/Outfits route aggregates.");
        }
        finally { Directory.Delete(root, true); }
    }

    private static void RunPhotoStartupChecks()
    {
        CheckCatalogPresentationContract();
        CheckPhotoPresentationScheduler();
        // Catch full-resolution decode/PNG encoding on the catalogue validation path.
        // Measure managed PNG overhead, not native decoder/WPF peak memory.
        var root = Directory.CreateTempSubdirectory("wardrobe-photo-startup-").FullName;
        try { CheckPhotoStartup(root); }
        finally { Directory.Delete(root, true); }
    }

    private static void CheckPhotoPresentationScheduler()
    {
        using var scheduler = new PhotoPresentationScheduler();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = 0;
        var maximumRunning = 0;
        var secondRuns = 0;

        var first = scheduler.ScheduleAsync(async cancellation =>
        {
            maximumRunning = Math.Max(maximumRunning, Interlocked.Increment(ref running));
            firstStarted.SetResult();
            try { await Task.Delay(Timeout.InfiniteTimeSpan, cancellation); }
            finally { Interlocked.Decrement(ref running); }
        });
        firstStarted.Task.GetAwaiter().GetResult();
        var second = scheduler.ScheduleAsync(_ =>
        {
            maximumRunning = Math.Max(maximumRunning, Interlocked.Increment(ref running));
            Interlocked.Increment(ref secondRuns);
            Interlocked.Decrement(ref running);
            return Task.CompletedTask;
        });

        Task.WhenAll(first, second).GetAwaiter().GetResult();
        Require(secondRuns == 1 && maximumRunning == 1,
            "Latest photo presentation request replaces stale work without concurrent decodes");
    }

    private static void CheckCatalogPresentationContract()
    {
        var controller = typeof(MainWindow).Assembly.GetType("Wardrobe.App.CatalogPresentationController");
        Require(controller is not null, "Catalog presentation has a bounded visible-photo scheduler");
        Require(controller!.GetMethod("Refresh") is not null && controller.GetMethod("PresentVisiblePhotosAsync") is not null,
            "Catalog presentation exposes metadata filtering and visible-photo preparation");
    }

    private static void CheckPhotoStartup(string root)
    {
        var path = Path.Combine(root, "camera.jpg");
        using (var image = new Image<Rgba32>(4000, 3000))
        {
            var random = new Random(1979);
            image.ProcessPixelRows(accessor =>
            {
                for (var y = 0; y < accessor.Height; y++)
                {
                    var row = accessor.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                        row[x] = new((byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
                }
            });
            image.SaveAsJpeg(path);
        }
        var loader = typeof(MainWindow).Assembly.GetType("Wardrobe.App.PhotoBitmapLoader")!;
        var canLoad = loader.GetMethod("CanLoad")!;
        var load = loader.GetMethod("Load")!;
        var smallPath = Path.Combine(root, "warmup.jpg");
        using (var small = new Image<Rgba32>(32, 24)) small.SaveAsJpeg(smallPath);
        canLoad.Invoke(null, [smallPath]);
        load.Invoke(null, [smallPath, 160]);

        Configuration.Default.MemoryAllocator.ReleaseRetainedResources();
        var before = GC.GetTotalAllocatedBytes(true);
        var readable = (bool)canLoad.Invoke(null, [path])!;
        var allocated = GC.GetTotalAllocatedBytes(true) - before;
        Require(readable && allocated < 32 * 1024 * 1024,
            $"Catalogue validation avoids full camera PNG allocation ({allocated / 1024 / 1024} MiB)");

        Configuration.Default.MemoryAllocator.ReleaseRetainedResources();
        before = GC.GetTotalAllocatedBytes(true);
        var preview = (BitmapImage)load.Invoke(null, [path, 160])!;
        allocated = GC.GetTotalAllocatedBytes(true) - before;
        Require(preview.PixelWidth == 160 && preview.PixelHeight == 120 && preview.IsFrozen && allocated < 32 * 1024 * 1024,
            $"Thumbnail preserves aspect ratio without full camera PNG allocation ({allocated / 1024 / 1024} MiB)");
        var full = (BitmapImage)load.Invoke(null, [path, null])!;
        Require(full.PixelWidth == 4000 && full.PixelHeight == 3000, "Unbounded viewer preserves full camera resolution");
        var hero = (BitmapImage)load.Invoke(null, [path, 640])!;
        Require(hero.PixelWidth == 640 && hero.PixelHeight == 480, "Hero preview uses its requested width and preserves aspect ratio");
        var clearThumbnailCache = loader.GetMethod("ClearThumbnailCache", BindingFlags.Static | BindingFlags.NonPublic)!;
        clearThumbnailCache.Invoke(null, null);
        var firstThumbnail = (BitmapImage)load.Invoke(null, [path, 160])!;
        var repeatedThumbnail = (BitmapImage)load.Invoke(null, [path, 160])!;
        Require(ReferenceEquals(firstThumbnail, repeatedThumbnail),
            "Repeated tile reads reuse the same reduced bitmap instead of decoding it again");
        var damaged = Path.Combine(root, "bad.jpg");
        File.WriteAllText(damaged, "not a photograph");
        Require(!(bool)canLoad.Invoke(null, [damaged])!, "Fast validation still rejects corrupt photos");
        var photos = Path.Combine(root, "photos");
        Directory.CreateDirectory(photos);
        using var portrait = new Image<Rgba32>(2048, 2560);
        portrait.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < accessor.Height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < row.Length; x++) row[x] = new((byte)(x * 13), (byte)(y * 7), (byte)(x * y));
            }
        });
        var rows = new List<ClothingItem>();
        for (var index = 0; index < 4; index++)
        {
            var id = "W90" + index;
            var dir = Path.Combine(photos, id); Directory.CreateDirectory(dir);
            var webpPath = Path.Combine(dir, "front.webp");
            portrait.SaveAsWebp(webpPath, new WebpEncoder
            {
                FileFormat = index % 2 == 0 ? WebpFileFormatType.Lossless : WebpFileFormatType.Lossy
            });
            Require((bool)canLoad.Invoke(null, [webpPath])!, "Large lossy/lossless WebP remains readable");
            var webpPreview = (BitmapImage)load.Invoke(null, [webpPath, 160])!;
            Require(webpPreview.PixelWidth == 160 && webpPreview.PixelHeight == 200,
                "Portrait WebP thumbnail preserves its literal 4:5 dimensions");
            var encodedPreview = ((MemoryStream)webpPreview.StreamSource).ToArray();
            Require(System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(encodedPreview.AsSpan(16, 4)) <= 160 &&
                System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(encodedPreview.AsSpan(20, 4)) <= 200,
                "WebP thumbnail encodes reduced pixels before WPF retains its PNG source");
            var item = ClothingItem.Create(id, "Camisa");
            item.AddPhoto(new(id + "/front.webp", PhotoRole.Front, "front.webp", "front.webp"));
            rows.Add(item);
        }
        var lazyTimer = Stopwatch.StartNew();
        var lazyRows = rows.Select(item => new ItemRow(item, photos, preparePhotoPresentation: false)).ToArray();
        lazyTimer.Stop();
        Require(lazyRows.All(row => row.PreviewPath is null && row.Photos.Count == 0) && lazyTimer.Elapsed < TimeSpan.FromSeconds(1),
            $"Catalogue construction defers photo validation until a garment is displayed ({lazyTimer.Elapsed.TotalSeconds:0.00}s)");
        var prepared = lazyRows[1].PreparePhotoPresentationAsync().GetAwaiter().GetResult();
        Require(lazyRows[1].PreviewPath is null && lazyRows[1].Photos.Count == 0 && prepared.PreviewPath is not null,
            "Background photo preparation does not mutate a card before the UI applies it");
        lazyRows[1].ApplyPhotoPresentation(prepared);
        Require(lazyRows[1].PreviewPath is not null && lazyRows[1].Photos.Single().OriginalAvailable,
            "Prepared photo presentation can be applied on the UI thread");
        lazyRows[2].RefreshPhotoPresentationAsync().GetAwaiter().GetResult();
        Require(lazyRows[2].PreviewPath is not null && lazyRows[2].Photos.Single().OriginalAvailable,
            "Deferred card can complete its photo presentation without a synchronous constructor read");
        var superseded = lazyRows[0].PrepareThumbnailPresentationAsync().GetAwaiter().GetResult();
        lazyRows[0].RefreshPhotoPresentation();
        var currentPhoto = lazyRows[0].PreviewPath;
        lazyRows[0].ApplyPhotoPresentation(superseded with { PreviewPath = "stale-photo-must-not-appear" });
        Require(lazyRows[0].PreviewPath == currentPhoto, "Changing photo preference rejects an older queued thumbnail presentation");
        Require(lazyRows[0].PreviewPath is not null && lazyRows[0].Photos.Single().OriginalAvailable,
            "Displayed garment still validates and exposes its full photo choices");
        var timer = Stopwatch.StartNew();
        var catalogRows = rows.Select(item => new ItemRow(item, photos)).ToArray();
        timer.Stop();
        Require(catalogRows.All(row => row.PreviewPath is not null && row.Photos.Single().OriginalAvailable) && timer.Elapsed < TimeSpan.FromSeconds(20),
            $"Real catalogue rows validate large WebP without full-resolution PNG work ({timer.Elapsed.TotalSeconds:0.00}s)");
        using var wide = new Image<Rgba32>(4000, 40, new Rgba32(30, 60, 90));
        var widePath = Path.Combine(root, "wide.png"); wide.SaveAsPng(widePath);
        var widePreview = (BitmapImage)load.Invoke(null, [widePath, 400])!;
        Require(widePreview.PixelWidth == 400 && widePreview.PixelHeight == 4, "Extreme-aspect PNG preview keeps its aspect ratio");
        Console.WriteLine("PASS: Managed PNG overhead reduced; large WebP catalogue, preview dimensions, original viewer and corrupt-photo checks preserved.");
    }
}
