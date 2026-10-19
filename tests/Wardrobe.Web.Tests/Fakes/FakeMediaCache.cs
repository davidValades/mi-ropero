using Wardrobe.Web.Media;

namespace Wardrobe.Web.Tests.Fakes;

internal sealed class FakeMediaCache : IMediaCacheStorage
{
    private readonly HashSet<string> _essential = new(StringComparer.Ordinal);
    private readonly HashSet<string> _onDemand = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _references = new(StringComparer.Ordinal);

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

    public Task<string?> GetCachedObjectUrlAsync(string sha256, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_essential.Contains(sha256) && !_onDemand.Contains(sha256)) return Task.FromResult<string?>(null);
        var url = $"blob:fake/{sha256}";
        _references[url] = _references.GetValueOrDefault(url) + 1;
        return Task.FromResult<string?>(url);
    }

    public Task ReleaseObjectUrlAsync(string objectUrl, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_references.TryGetValue(objectUrl, out var count))
        {
            if (count == 1) _references.Remove(objectUrl); else _references[objectUrl] = count - 1;
        }
        return Task.CompletedTask;
    }

    public Task ClearOnDemandAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _onDemand.Clear();
        return Task.CompletedTask;
    }
}
