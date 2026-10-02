using Wardrobe.Contracts;

namespace Wardrobe.Web.Offline;

public interface ILocalWardrobeStore
{
    Task<LocalWardrobeState> ReadAsync(CancellationToken cancellationToken);
    Task SaveSnapshotAsync(LocalWardrobeState state, CancellationToken cancellationToken);
    Task<bool> TrySaveSnapshotAsync(LocalWardrobeState expected, LocalWardrobeState next, CancellationToken cancellationToken);
    Task EnqueueAsync(SyncOperation operation, CancellationToken cancellationToken);
    Task<IReadOnlyList<SyncOperation>> GetOutboxAsync(CancellationToken cancellationToken);
    Task MarkAppliedAsync(IEnumerable<Guid> operationIds, long cursor, CancellationToken cancellationToken);
    Task ApplyRemoteAsync(IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull, CancellationToken cancellationToken);
    Task ClearForSignOutAsync(CancellationToken cancellationToken);
}
