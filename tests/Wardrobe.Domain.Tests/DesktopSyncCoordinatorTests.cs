using Wardrobe.Contracts;
using Wardrobe.DesktopSync;
using Wardrobe.Domain.Tests.Fakes;
using Wardrobe.Persistence.Sync;
using System.Text.Json;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class DesktopSyncCoordinatorTests
{
    [Fact]
    public async Task SyncUploadsPhotoBeforePushingItsGarmentOperation()
    {
        var (store, photosRoot) = DesktopSyncFixtures.CreateStoreWithLocalGarment();
        var client = new RecordingCloudClient();
        var coordinator = new DesktopSyncCoordinator(
            store,
            client,
            new LocalPhotoProvider(photosRoot),
            new RemoteChangeApplier(store),
            TimeProvider.System);

        var result = await coordinator.SynchronizeAsync(CancellationToken.None);

        Assert.Equal(["media:W901/front.jpg", "push:W901", "pull"], client.Calls);
        Assert.Equal(0, result.PendingCount);
        var pushed = Assert.Single(client.PushedOperations);
        var snapshot = JsonSerializer.Deserialize<GarmentSnapshot>(pushed.PayloadJson, CatalogSnapshotMapper.JsonOptions)!;
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(snapshot.Photos).Sha256));
    }

    [Fact]
    public async Task ApplyingRemoteChangeDoesNotCreateNewOutboxEntry()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var applier = new RemoteChangeApplier(store);

        await applier.ApplyPullAsync(DesktopSyncFixtures.RemoteGarmentPull(version: 8), CancellationToken.None);

        Assert.Empty(store.GetPendingSyncOperations());
        Assert.Equal(8, store.GetLocalSyncState().VersionFor(SyncEntityKind.Garment, "W901"));
    }
}
