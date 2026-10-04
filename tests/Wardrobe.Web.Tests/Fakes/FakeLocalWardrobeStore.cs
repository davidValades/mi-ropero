using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.Tests.Fakes;

internal sealed class FakeLocalWardrobeStore : ILocalWardrobeStore
{
    private LocalWardrobeState _state = LocalWardrobeState.Empty;
    public bool FailWrites { get; set; }

    public string RawJson => JsonSerializer.Serialize(_state, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public Task<LocalWardrobeState> ReadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_state);
    }

    public Task SaveSnapshotAsync(LocalWardrobeState state, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _state = state.Normalize();
        return Task.CompletedTask;
    }

    public Task EnqueueAsync(SyncOperation operation, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _state = (_state with { Outbox = [.. _state.Outbox, operation] }).Normalize();
        return Task.CompletedTask;
    }

    public Task<bool> TrySaveSnapshotAsync(LocalWardrobeState expected, LocalWardrobeState next, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (FailWrites) throw new IOException("Storage unavailable");
        if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(_state.Normalize()), JsonSerializer.SerializeToElement(expected.Normalize())))
            return Task.FromResult(false);
        _state = next.Normalize();
        return Task.FromResult(true);
    }

    public Task<IReadOnlyList<SyncOperation>> GetOutboxAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_state.Outbox);
    }

    public Task MarkAppliedAsync(IEnumerable<Guid> operationIds, long cursor, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (cursor < 0) throw new ArgumentOutOfRangeException(nameof(cursor));
        var acknowledged = operationIds.ToHashSet();
        _state = _state with
        {
            Cursor = Math.Max(_state.Cursor, cursor),
            Outbox = _state.Outbox.Where(operation => !acknowledged.Contains(operation.OperationId)).ToArray()
        };
        return Task.CompletedTask;
    }

    public Task ApplyRemoteAsync(IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _state = LocalWardrobeState.ApplyRemote(_state, receipts, pull);
        return Task.CompletedTask;
    }

    public Task ClearForSignOutAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _state = LocalWardrobeState.Empty;
        return Task.CompletedTask;
    }
}
