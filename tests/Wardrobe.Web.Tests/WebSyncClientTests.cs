using Wardrobe.Web.Sync;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Tests.Fakes;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WebSyncClientTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task IdentityReplacedDuringPullDoesNotApplyOldDeviceDataOrExposeReceipts()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();
        await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = operation.DeviceId, IsOfflineEligible = true, Outbox = [operation] }, default);
        var replacement = Guid.NewGuid();
        var api = new ScriptedWardrobeApiClient
        {
            OnPull = async (_, ct) =>
            {
                await store.SaveSnapshotAsync(LocalWardrobeState.Empty with { DeviceId = replacement, IsOfflineEligible = true }, ct);
                return new(1, [new(1, SyncEntityKind.Outfit, operation.EntityId, SyncOperationKind.Upsert, 1,
                    operation.ClientChangedAtUtc, operation.PayloadJson)]);
            }
        };
        var result = await new WebSyncClient(api, store).SynchronizeWithReceiptsAsync(default);
        Assert.Equal(SyncStatus.AuthenticationRequired, result.Status);
        Assert.Empty(result.Receipts);
        var saved = await store.ReadAsync(default);
        Assert.Equal(replacement, saved.DeviceId); Assert.Equal(0, saved.Cursor);
        Assert.Empty(saved.Outfits); Assert.Empty(saved.Outbox);
    }

    [Fact]
    public async Task OnlineSyncWithConcurrentSaveReturnsPendingChanges()
    {
        var store = new FakeLocalWardrobeStore();
        var first = WebFixtures.SavedOutfitOperation();
        var next = first with { OperationId = Guid.NewGuid(), ClientChangedAtUtc = first.ClientChangedAtUtc.AddMilliseconds(1) };
        await store.EnqueueAsync(first, CancellationToken.None);
        var status = await new WebSyncClient(new ConcurrentSaveApi(store, next), store).SynchronizeAsync(CancellationToken.None);

        Assert.Equal([next.OperationId], (await store.ReadAsync(CancellationToken.None)).Outbox.Select(operation => operation.OperationId));
        Assert.Equal(SyncStatus.PendingChanges, status);
        Assert.NotEqual(SyncStatus.OfflineWithPendingChanges, status);
        Assert.NotEqual(SyncStatus.Failed, status);
    }

    private sealed class ConcurrentSaveApi(FakeLocalWardrobeStore store, SyncOperation next) : IWardrobeApiClient
    {
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<SyncOperationReceipt>>(request.Operations.Select(operation => new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Applied, 1, null)).ToArray());

        public async Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken)
        {
            await store.EnqueueAsync(next, cancellationToken);
            return new SyncPullResponse(1, []);
        }
    }

    [Fact]
    public async Task OfflineSaveRemainsQueuedUntilTheNextSuccessfulSynchronize()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();
        await store.EnqueueAsync(operation, CancellationToken.None);
        var api = new FakeWardrobeApiClient().Offline();
        var client = new WebSyncClient(api, store);

        var offline = await client.SynchronizeAsync(CancellationToken.None);

        Assert.Equal(SyncStatus.OfflineWithPendingChanges, offline);
        Assert.Equal([operation], (await store.ReadAsync(CancellationToken.None)).Outbox);

        var online = await new WebSyncClient(api.AcceptingOperations(), store).SynchronizeAsync(CancellationToken.None);

        Assert.Equal(SyncStatus.Synchronized, online);
        Assert.Empty((await store.ReadAsync(CancellationToken.None)).Outbox);
    }

    [Fact]
    public async Task ExpiredSessionDoesNotDiscardQueuedOutfit()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();
        await store.EnqueueAsync(operation, CancellationToken.None);
        var client = new WebSyncClient(new FakeWardrobeApiClient().RequireAuthentication(), store);

        var status = await client.SynchronizeAsync(CancellationToken.None);

        Assert.Equal(SyncStatus.AuthenticationRequired, status);
        Assert.Equal([operation], (await store.ReadAsync(CancellationToken.None)).Outbox);
    }

    [Fact]
    public async Task OldWearUndoCapabilityKeepsPendingUndoWearLocally()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = new SyncOperation(Guid.NewGuid(), Guid.NewGuid(), SyncEntityKind.Wear,
            "W001|2026-10-06", SyncOperationKind.UndoWear, 1, new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero),
            JsonSerializer.Serialize(new WearUndoSnapshot("W001", new(2026, 10, 6), Guid.NewGuid()), Json));
        await store.EnqueueAsync(operation, CancellationToken.None);
        var api = new ScriptedWardrobeApiClient { Capabilities = new SyncCapabilities(0, 1) };

        var result = await new WebSyncClient(api, store).SynchronizeWithReceiptsAsync(CancellationToken.None);

        Assert.Equal(SyncStatus.CompatibilityRequired, result.Status);
        Assert.Empty(result.Receipts);
        Assert.Empty(api.Requests);
        Assert.Equal([operation.OperationId], (await store.ReadAsync(CancellationToken.None)).Outbox.Select(queued => queued.OperationId));
    }
}
