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
    public async Task SyncRecoversPreviouslyRejectedIdentityWithoutDuplicatingAcceptedOperations()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(Wardrobe.Domain.ClothingItem.Create("W901", "Camisa"));
        var original = Assert.Single(store.GetPendingSyncOperations()).Operation;
        var sent = new List<SyncOperation>();
        var cloud = new IdentityRejectionCloudClient(original.OperationId, sent);
        var coordinator = new DesktopSyncCoordinator(store, cloud,
            new LocalPhotoProvider(Path.Combine(Path.GetTempPath(), "unused-photos")),
            new RemoteChangeApplier(store), TimeProvider.System);

        var result = await coordinator.SynchronizeAsync(CancellationToken.None);

        Assert.Empty(result.RecoverableErrors);
        Assert.Empty(store.GetPendingSyncOperations());
        Assert.Equal(2, sent.Count);
        Assert.Equal(original.OperationId, sent[0].OperationId);
        Assert.NotEqual(original.OperationId, sent[1].OperationId);
        Assert.Equal(original.PayloadJson, sent[1].PayloadJson);
        Assert.Equal(original.ClientChangedAtUtc, sent[1].ClientChangedAtUtc);
        Assert.NotNull(store.GetById("W901"));
    }

    [Fact]
    public async Task RenewedOperationKeepsItsKeyWhenAcknowledgementIsLost()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(Wardrobe.Domain.ClothingItem.Create("W901", "Camisa"));
        var original = Assert.Single(store.GetPendingSyncOperations()).Operation;
        var sent = new List<SyncOperation>();
        var cloud = new IdentityRejectionCloudClient(original.OperationId, sent, loseFirstAcceptance: true);
        var coordinator = new DesktopSyncCoordinator(store, cloud,
            new LocalPhotoProvider(Path.Combine(Path.GetTempPath(), "unused-photos")),
            new RemoteChangeApplier(store), TimeProvider.System);

        await Assert.ThrowsAsync<HttpRequestException>(() => coordinator.SynchronizeAsync(CancellationToken.None));
        var renewed = Assert.Single(store.GetPendingSyncOperations()).Operation;
        Assert.NotEqual(original.OperationId, renewed.OperationId);
        Assert.Equal(original.PayloadJson, renewed.PayloadJson);
        await coordinator.SynchronizeAsync(CancellationToken.None);
        Assert.Equal(renewed.OperationId, sent[2].OperationId);
        Assert.Empty(store.GetPendingSyncOperations());
    }

    [Fact]
    public async Task PersistentRejectionRetriesOnlyOnceAndKeepsPendingData()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(Wardrobe.Domain.ClothingItem.Create("W901", "Camisa"));
        var original = Assert.Single(store.GetPendingSyncOperations()).Operation;
        var sent = new List<SyncOperation>();
        var coordinator = new DesktopSyncCoordinator(store,
            new IdentityRejectionCloudClient(original.OperationId, sent, rejectEveryAttempt: true),
            new LocalPhotoProvider(Path.Combine(Path.GetTempPath(), "unused-photos")),
            new RemoteChangeApplier(store), TimeProvider.System);
        var result = await coordinator.SynchronizeAsync(CancellationToken.None);
        Assert.Equal(2, sent.Count);
        Assert.Equal(["invalid_operation"], result.RecoverableErrors);
        Assert.Equal(original.PayloadJson, Assert.Single(store.GetPendingSyncOperations()).Operation.PayloadJson);
    }

    private sealed class IdentityRejectionCloudClient(Guid rejectedId, List<SyncOperation> sent,
        bool rejectEveryAttempt = false, bool loseFirstAcceptance = false) : ICloudWardrobeClient
    {
        private bool _lostAcknowledgement;
        public Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken) =>
            Task.FromResult(new SyncPullResponse(afterRevision, []));
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
        {
            sent.AddRange(request.Operations);
            if (loseFirstAcceptance && !_lostAcknowledgement && request.Operations.All(operation => operation.OperationId != rejectedId))
            {
                _lostAcknowledgement = true;
                throw new HttpRequestException("Se perdió la respuesta de prueba después de aplicar la operación.");
            }
            IReadOnlyList<SyncOperationReceipt> receipts = request.Operations.Select(operation =>
                rejectEveryAttempt || operation.OperationId == rejectedId
                    ? new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Rejected, 0, "invalid_operation")
                    : new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Applied, 1, null)).ToArray();
            return Task.FromResult(receipts);
        }
    }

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
