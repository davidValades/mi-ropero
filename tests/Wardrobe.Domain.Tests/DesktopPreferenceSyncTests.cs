using Wardrobe.Contracts;
using Wardrobe.DesktopSync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class DesktopPreferenceSyncTests
{
    [Fact]
    public async Task SuperLikeDesktopCacheRefetchesIntensityOnceAfterLegacyBootstrap()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W1", "Camisa"));
        var key = OutfitPreferenceKey.Create(["W1"]);
        store.ApplyOutfitPreferenceCatalog(new(10, [new(key, ["W1"], OutfitPreferenceValue.Like, false, 2)]));
        var cloud = new PreferenceCloud(2, true);
        var coordinator = new DesktopSyncCoordinator(store, cloud, new LocalPhotoProvider(root), new(store), TimeProvider.System);
        await coordinator.SynchronizeAsync(default);
        Assert.True(Assert.Single(store.GetOutfitPreferences()).IsSuperLike);
        Assert.Equal(1, cloud.CatalogReads);
        await coordinator.SynchronizeAsync(default);
        Assert.Equal(1, cloud.CatalogReads);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PreferenceCapabilityBootstrapsOrRetainsPendingChanges(int protocol)
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var cloud = new PreferenceCloud(protocol);
        if (protocol == 0)
        {
            store.Save(ClothingItem.Create("W1", "Camisa"));
            store.SetOutfitPreference(["W1"], OutfitPreferenceValue.Like);
        }
        var coordinator = new DesktopSyncCoordinator(store, cloud, new LocalPhotoProvider(root), new(store), TimeProvider.System);
        var result = await coordinator.SynchronizeAsync(default);
        Assert.Equal(0, store.GetLocalSyncState().Cursor);
        if (protocol == 0)
        {
            Assert.Equal(2, result.PendingCount); Assert.NotEmpty(result.RecoverableErrors); Assert.Equal(0, cloud.Pushes);
        }
        else
        {
            Assert.True(store.IsOutfitPreferenceCatalogInitialized);
            Assert.Equal(OutfitPreferenceValue.Like, store.GetOutfitPreferences().Single().Value);
        }
    }

    private sealed class PreferenceCloud(int protocol, bool strong = false) : ICloudWardrobeClient
    {
        public int Pushes { get; private set; }
        public int CatalogReads { get; private set; }
        public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken ct) => Task.FromResult(new SyncCapabilities(1, 2) { RecommendationProtocol = protocol, SuperLikeProtocol = strong ? 1 : 0 });
        public Task<OutfitPreferenceCatalogSnapshot> GetOutfitPreferencesAsync(CancellationToken ct)
        {
            CatalogReads++;
            return Task.FromResult(new OutfitPreferenceCatalogSnapshot(10, [new(OutfitPreferenceKey.Create(["W1"]), ["W1"], OutfitPreferenceValue.Like, false, 2) { IsSuperLike = strong }]));
        }
        public Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken ct) => Task.CompletedTask;
        public Task<SyncPullResponse> PullAsync(long after, CancellationToken ct) => Task.FromResult(new SyncPullResponse(after, []));
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken ct)
        { Pushes++; return Task.FromResult<IReadOnlyList<SyncOperationReceipt>>([]); }
    }
}
