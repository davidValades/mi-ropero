using Microsoft.JSInterop;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.Media;

public sealed class BrowserMediaCache(ILocalWardrobeStore local, IMediaCacheStorage storage) : IMediaCache
{
    public async Task<MediaAvailability> EnsureAsync(PhotoSnapshot photo, MediaDemand demand, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var assets = AssetsFor(photo, demand);
        if (assets.Count == 0)
            return new MediaAvailability(false, false, null);

        var downloadedNow = false;
        foreach (var asset in assets)
        {
            MediaStorageResult result;
            try
            {
                result = await storage.EnsureAsync(asset.Sha256, asset.IsEssential, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (JSException)
            {
                return new MediaAvailability(false, downloadedNow, "No se ha podido descargar la foto ahora mismo.");
            }

            if (!result.IsAvailable)
                return new MediaAvailability(false, downloadedNow, result.Error ?? "La foto no está disponible en este armario.");

            downloadedNow |= result.IsDownloadedNow;
        }

        return new MediaAvailability(true, downloadedNow, null);
    }

    public async Task<DownloadAllResult> DownloadFullLibraryAsync(IProgress<DownloadProgress> progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var current = await local.ReadAsync(cancellationToken);
        var assets = current.Garments.Values
            .Where(garment => !garment.IsDeleted)
            .SelectMany(garment => garment.Photos ?? [])
            .SelectMany(photo => AssetsFor(photo, MediaDemand.DownloadAll))
            .GroupBy(asset => asset.Sha256, StringComparer.Ordinal)
            .Select(group => group.OrderByDescending(asset => asset.IsEssential).First())
            .ToArray();

        var downloaded = 0;
        var alreadyCached = 0;
        var bytesDownloaded = 0L;
        try
        {
            for (var index = 0; index < assets.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var asset = assets[index];
                var result = await storage.EnsureAsync(asset.Sha256, asset.IsEssential, cancellationToken);
                if (!result.IsAvailable)
                    return new DownloadAllResult(downloaded, alreadyCached, false, result.Error ?? "No se ha podido descargar una foto.");

                if (result.IsDownloadedNow)
                {
                    downloaded++;
                    bytesDownloaded += asset.Bytes ?? 0;
                }
                else
                {
                    alreadyCached++;
                }

                progress.Report(new DownloadProgress(index + 1, assets.Length, bytesDownloaded));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new DownloadAllResult(downloaded, alreadyCached, true);
        }
        catch (JSException)
        {
            return new DownloadAllResult(downloaded, alreadyCached, false, "No se ha podido descargar una foto ahora mismo.");
        }

        return new DownloadAllResult(downloaded, alreadyCached, false);
    }

    public Task ClearOnDemandMediaAsync(CancellationToken cancellationToken) => storage.ClearOnDemandAsync(cancellationToken);

    public Task<bool> ContainsAsync(string sha256, CancellationToken cancellationToken) => storage.ContainsAsync(sha256, cancellationToken);

    public Task<string?> GetCachedObjectUrlAsync(PhotoSnapshot photo, MediaDemand demand, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(photo);
        var asset = AssetsFor(photo, demand).FirstOrDefault();
        return asset is null
            ? Task.FromResult<string?>(null)
            : storage.GetCachedObjectUrlAsync(asset.Sha256, cancellationToken);
    }

    public Task ReleaseObjectUrlAsync(string objectUrl, CancellationToken cancellationToken) =>
        storage.ReleaseObjectUrlAsync(objectUrl, cancellationToken);

    private static IReadOnlyList<MediaAsset> AssetsFor(PhotoSnapshot photo, MediaDemand demand)
    {
        if (string.IsNullOrWhiteSpace(photo.Sha256))
            return [];

        var studio = new MediaAsset(photo.Sha256, photo.Bytes, photo.Role == PhotoRole.Front);
        var original = string.IsNullOrWhiteSpace(photo.SourceSha256) ||
                       string.Equals(photo.SourceSha256, photo.Sha256, StringComparison.OrdinalIgnoreCase)
            ? null
            : new MediaAsset(photo.SourceSha256, photo.SourceBytes, false);

        return demand switch
        {
            MediaDemand.StudioOnly when studio.IsEssential => [studio],
            MediaDemand.StudioOnly => [],
            MediaDemand.OpenDetail when original is not null => [original],
            MediaDemand.OpenDetail => [studio],
            MediaDemand.DownloadAll when original is not null => [studio, original],
            MediaDemand.DownloadAll => [studio],
            _ => []
        };
    }

    private sealed record MediaAsset(string Sha256, long? Bytes, bool IsEssential);
}

public sealed class CacheStorageMediaStorage(IJSRuntime javascript) : IMediaCacheStorage, IAsyncDisposable
{
    private readonly IJSRuntime _javascript = javascript;
    private Task<IJSObjectReference>? _module;

    public async Task<MediaStorageResult> EnsureAsync(string sha256, bool essential, CancellationToken cancellationToken) =>
        await (await ModuleAsync()).InvokeAsync<MediaStorageResult>("ensure", cancellationToken, sha256, essential);

    public async Task<bool> ContainsAsync(string sha256, CancellationToken cancellationToken) =>
        await (await ModuleAsync()).InvokeAsync<bool>("contains", cancellationToken, sha256);

    public async Task<string?> GetCachedObjectUrlAsync(string sha256, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var module = await ModuleAsync();
        cancellationToken.ThrowIfCancellationRequested();
        // Once JS has acquired a reference, observe its result even if the caller
        // cancels. Cancelling interop itself could discard the URL and leak it.
        var url = await module.InvokeAsync<string?>("getCachedObjectUrl", sha256);
        if (cancellationToken.IsCancellationRequested)
        {
            if (url is not null) await module.InvokeVoidAsync("releaseObjectUrl", url);
            cancellationToken.ThrowIfCancellationRequested();
        }
        return url;
    }

    public async Task ReleaseObjectUrlAsync(string objectUrl, CancellationToken cancellationToken) =>
        await (await ModuleAsync()).InvokeVoidAsync("releaseObjectUrl", cancellationToken, objectUrl);

    public async Task ClearOnDemandAsync(CancellationToken cancellationToken) =>
        await (await ModuleAsync()).InvokeVoidAsync("clearOnDemand", cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
            await (await _module).DisposeAsync();
    }

    private Task<IJSObjectReference> ModuleAsync() =>
        _module ??= _javascript.InvokeAsync<IJSObjectReference>("import", "./js/media-cache.js").AsTask();
}
