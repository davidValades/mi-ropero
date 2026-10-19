using Wardrobe.Contracts;

namespace Wardrobe.Web.Media;

public enum MediaDemand
{
    StudioOnly,
    OpenDetail,
    DownloadAll
}

public sealed record MediaAvailability(bool IsAvailableOffline, bool IsDownloadedNow, string? Error);
public sealed record DownloadProgress(int Completed, int Total, long BytesDownloaded);
public sealed record DownloadAllResult(int Downloaded, int AlreadyCached, bool IsCancelled, string? Error = null);

public interface IMediaCache
{
    Task<MediaAvailability> EnsureAsync(PhotoSnapshot photo, MediaDemand demand, CancellationToken cancellationToken);
    Task<DownloadAllResult> DownloadFullLibraryAsync(IProgress<DownloadProgress> progress, CancellationToken cancellationToken);
    Task ClearOnDemandMediaAsync(CancellationToken cancellationToken);
    Task<bool> ContainsAsync(string sha256, CancellationToken cancellationToken);
    Task<string?> GetCachedObjectUrlAsync(PhotoSnapshot photo, MediaDemand demand, CancellationToken cancellationToken);
    Task ReleaseObjectUrlAsync(string objectUrl, CancellationToken cancellationToken);
}

public interface IMediaCacheStorage
{
    Task<MediaStorageResult> EnsureAsync(string sha256, bool essential, CancellationToken cancellationToken);
    Task<bool> ContainsAsync(string sha256, CancellationToken cancellationToken);
    Task<string?> GetCachedObjectUrlAsync(string sha256, CancellationToken cancellationToken);
    Task ReleaseObjectUrlAsync(string objectUrl, CancellationToken cancellationToken);
    Task ClearOnDemandAsync(CancellationToken cancellationToken);
}

public sealed record MediaStorageResult(bool IsAvailable, bool IsDownloadedNow, string? Error);
