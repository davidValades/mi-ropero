using Wardrobe.Web.Sync;
using Wardrobe.Contracts;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WebSyncClientTests
{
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
}
