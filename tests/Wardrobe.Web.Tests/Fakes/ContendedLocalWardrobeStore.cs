using Wardrobe.Contracts;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.Tests.Fakes;
internal sealed class ContendedLocalWardrobeStore(FakeLocalWardrobeStore inner, Func<Task>? onAttempt = null) : ILocalWardrobeStore
{
    public List<LocalWardrobeState> Attempts { get; } = [];
    public async Task<bool> TrySaveSnapshotAsync(LocalWardrobeState expected, LocalWardrobeState next, CancellationToken ct) { Attempts.Add(next); if (onAttempt is not null) await onAttempt(); return false; }
    public Task<LocalWardrobeState> ReadAsync(CancellationToken ct) => inner.ReadAsync(ct);
    public Task SaveSnapshotAsync(LocalWardrobeState state, CancellationToken ct) => inner.SaveSnapshotAsync(state, ct);
    public Task EnqueueAsync(SyncOperation op, CancellationToken ct) => inner.EnqueueAsync(op, ct);
    public Task<IReadOnlyList<SyncOperation>> GetOutboxAsync(CancellationToken ct) => inner.GetOutboxAsync(ct);
    public Task MarkAppliedAsync(IEnumerable<Guid> ids, long cursor, CancellationToken ct) => inner.MarkAppliedAsync(ids, cursor, ct);
    public Task ApplyRemoteAsync(IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull, CancellationToken ct) => inner.ApplyRemoteAsync(receipts, pull, ct);
    public Task ClearForSignOutAsync(CancellationToken ct) => inner.ClearForSignOutAsync(ct);
}
