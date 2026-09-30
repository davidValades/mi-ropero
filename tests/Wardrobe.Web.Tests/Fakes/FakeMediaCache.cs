using Wardrobe.Web.Media;

namespace Wardrobe.Web.Tests.Fakes;

internal sealed class FakeMediaCache : IMediaCacheStorage
{
    private readonly HashSet<string> _essential = new(StringComparer.Ordinal);
    private readonly HashSet<string> _onDemand = new(StringComparer.Ordinal);

    public Task<MediaStorageResult> EnsureAsync(string sha256, bool essential, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var target = essential ? _essential : _onDemand;
        var downloadedNow = target.Add(sha256);
        return Task.FromResult(new MediaStorageResult(true, downloadedNow, null));
    }

    public Task<bool> ContainsAsync(string sha256, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_essential.Contains(sha256) || _onDemand.Contains(sha256));
    }

    public Task<string?> GetCachedObjectUrlAsync(string sha256, CancellationToken cancellationToken) =>
        Task.FromResult<string?>(_essential.Contains(sha256) || _onDemand.Contains(sha256) ? $"blob:fake/{sha256}" : null);

    public Task ClearOnDemandAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _onDemand.Clear();
        return Task.CompletedTask;
    }
}
