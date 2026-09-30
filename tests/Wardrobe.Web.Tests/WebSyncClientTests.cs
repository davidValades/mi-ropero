using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WebSyncClientTests
{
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
