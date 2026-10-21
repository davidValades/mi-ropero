using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media.Imaging;

namespace Wardrobe.App;

/// <summary>Derivative files only. Never modifies source photos or primary-photo preferences.</summary>
public sealed class GalleryThumbnailStore
{
    private readonly string cacheRoot;
    private readonly Func<string, int, BitmapImage> _decode;
    public GalleryThumbnailStore(string cacheRoot) : this(cacheRoot, (path, width) => PhotoBitmapLoader.Load(path, width)) { }
    internal GalleryThumbnailStore(string cacheRoot, Func<string, int, BitmapImage> decode)
    { this.cacheRoot = cacheRoot; _decode = decode; }
    public static GalleryThumbnailStore Shared { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiRopero", "cache", "thumbnails-v1"));
    // Shared across instances: a cold catalogue cannot decode dozens of phone originals in parallel.
    private static readonly SemaphoreSlim DecodeSlot = new(1);
    private readonly ConcurrentDictionary<string, Lazy<Task<BitmapImage>>> _pending = new();
    private readonly Dictionary<string, BitmapImage> _memory = new();
    private readonly object _memoryLock = new();
    private int _writes;

    public async Task<BitmapImage> GetOrCreateAsync(string path, int requestedWidth, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var file = new FileInfo(path);
        var width = requestedWidth <= 192 ? 192 : requestedWidth <= 384 ? 384 : 768;
        var identity = $"{file.FullName.ToUpperInvariant()}|{file.Length}|{file.LastWriteTimeUtc.Ticks}|{width}";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        lock (_memoryLock) if (_memory.TryGetValue(key, out var bitmap)) return bitmap;
        var work = _pending.GetOrAdd(key, _ => new Lazy<Task<BitmapImage>>(async () =>
        {
            try { return await Task.Run(() => CreateAsync(path, key, width)).ConfigureAwait(false); }
            finally { _pending.TryRemove(key, out var ignored); }
        }));
        try { return await work.Value.WaitAsync(ct).ConfigureAwait(false); }
        finally
        {
            // A cancelled consumer must not remove a task still used by another card.
            if (work.IsValueCreated && work.Value.IsCompleted) _pending.TryRemove(new KeyValuePair<string, Lazy<Task<BitmapImage>>>(key, work));
        }
    }

    private async Task<BitmapImage> CreateAsync(string path, string key, int width)
    {
        await DecodeSlot.WaitAsync().ConfigureAwait(false);
        try
        {
            lock (_memoryLock) if (_memory.TryGetValue(key, out var found)) return found;
            var target = Path.Combine(cacheRoot, key + ".png");
            BitmapImage? bitmap = null;
            try { if (File.Exists(target)) bitmap = Read(target); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.IO.FileFormatException) { }
            if (bitmap is null)
            {
                bitmap = _decode(path, width);
                // Optional cache failure never makes an existing garment photo unusable.
                string? temporary = null;
                try
                {
                    Directory.CreateDirectory(cacheRoot);
                    temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    using (var output = File.Create(temporary))
                    {
                        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); encoder.Save(output);
                    }
                    File.Move(temporary, target, true);
                    if (++_writes % 64 == 0) TrimDisk();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                finally { if (temporary is not null) { try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { } } }
            }
            lock (_memoryLock)
            {
                if (_memory.Count >= 48) _memory.Remove(_memory.Keys.First());
                _memory[key] = bitmap;
            }
            return bitmap;
        }
        finally { DecodeSlot.Release(); }
    }
    private static BitmapImage Read(string path)
    {
        using var stream = File.OpenRead(path);
        var image = new BitmapImage(); image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream; image.EndInit(); image.Freeze(); return image;
    }
    private void TrimDisk()
    {
        var files = new DirectoryInfo(cacheRoot).GetFiles("*.png").OrderByDescending(f => f.LastWriteTimeUtc).ToArray();
        long bytes = 0;
        foreach (var file in files)
        {
            bytes += file.Length;
            if (bytes <= 128L * 1024 * 1024) continue;
            file.Delete(); // regenerable derivatives exclusively, within this dedicated cache folder
        }
    }
}
