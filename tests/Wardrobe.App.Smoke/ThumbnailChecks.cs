using System.IO;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.App;

internal static partial class Program
{
    private static async Task RunThumbnailChecks()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-thumbnail-check-").FullName;
        var source = Path.Combine(root, "source.webp");
        using (var image = new Image<Rgba32>(800, 1000, Color.Red.ToPixel<Rgba32>())) image.SaveAsWebp(source);
        var store = new GalleryThumbnailStore(Path.Combine(root, "cache"));
        var first = await store.GetOrCreateAsync(source, 192);
        Require(first.IsFrozen && first.PixelWidth == 192 && first.PixelHeight == 240, "Thumbnail decodes reduced frozen pixels off the dispatcher");
        var repeated = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => store.GetOrCreateAsync(source, 192)));
        Require(repeated.All(b => ReferenceEquals(first, b)) && Directory.GetFiles(Path.Combine(root, "cache")).Length == 1,
            "Warm requests share one bounded cached thumbnail");
        using var decodeStarted = new ManualResetEventSlim(); using var decodeRelease = new ManualResetEventSlim();
        var decodes = 0;
        var coldStore = new GalleryThumbnailStore(Path.Combine(root, "cold-cache"), (path, width) =>
        {
            Interlocked.Increment(ref decodes); decodeStarted.Set();
            if (!decodeRelease.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Thumbnail decode barrier timed out");
            return PhotoBitmapLoader.Load(path, width);
        });
        using var cancelFirst = new CancellationTokenSource();
        var abandoned = coldStore.GetOrCreateAsync(source, 384, cancelFirst.Token);
        var coldRequests = Enumerable.Range(0, 12).Select(_ => coldStore.GetOrCreateAsync(source, 384)).ToArray();
        Require(decodeStarted.Wait(TimeSpan.FromSeconds(5)) && coldRequests.All(t => !t.IsCompleted), "Cold concurrent requests overlap a decoder held by a barrier");
        cancelFirst.Cancel();
        try { await abandoned; throw new InvalidOperationException("Cancelled thumbnail consumer completed"); }
        catch (OperationCanceledException) { Console.WriteLine("PASS: One cancelled consumer does not cancel the shared cold generation"); }
        decodeRelease.Set(); var cold = await Task.WhenAll(coldRequests);
        Require(decodes == 1 && cold.All(image => ReferenceEquals(image, cold[0])), "Twelve cold consumers perform exactly one generation and receive the same frozen result");
        var cache = Directory.GetFiles(Path.Combine(root, "cache")).Single();
        File.WriteAllText(cache, "corrupt");
        var reopened = new GalleryThumbnailStore(Path.Combine(root, "cache"));
        Require((await reopened.GetOrCreateAsync(source, 192)).PixelWidth == 192, "Corrupt persistent thumbnail recovers from original source");
        using (var image = new Image<Rgba32>(800, 1000, Color.Blue.ToPixel<Rgba32>())) image.SaveAsWebp(source);
        File.SetLastWriteTimeUtc(source, DateTime.UtcNow.AddSeconds(5));
        var changed = await store.GetOrCreateAsync(source, 192);
        Require(!ReferenceEquals(changed, first) && Directory.GetFiles(Path.Combine(root, "cache")).Length == 2,
            "Changing source invalidates persistent and memory thumbnail identity");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { await store.GetOrCreateAsync(source, 768, cancelled.Token); throw new InvalidOperationException("Cancellation ignored"); }
        catch (OperationCanceledException) { Console.WriteLine("PASS: Cancelled card cannot receive a stale thumbnail"); }
        Console.WriteLine("PASS: Persistent thumbnail checks.");
    }
}
