using Wardrobe.Contracts;
using Wardrobe.Persistence;

namespace Wardrobe.DesktopSync;

public sealed class RemoteChangeApplier(WardrobeStore store)
{
    private readonly WardrobeStore _store = store ?? throw new ArgumentNullException(nameof(store));

    public Task ApplyPullAsync(SyncPullResponse pull, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _store.ApplyRemoteSnapshot(pull);
        return Task.CompletedTask;
    }
}
