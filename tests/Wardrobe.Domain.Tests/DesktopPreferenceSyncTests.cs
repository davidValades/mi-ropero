using Wardrobe.Contracts;
using Wardrobe.DesktopSync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class DesktopPreferenceSyncTests
{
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

    private sealed class PreferenceCloud(int protocol) : ICloudWardrobeClient
    {
        public int Pushes { get; private set; }
        public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken ct) => Task.FromResult(new SyncCapabilities(1, 2) { RecommendationProtocol = protocol });
        public Task<OutfitPreferenceCatalogSnapshot> GetOutfitPreferencesAsync(CancellationToken ct) => Task.FromResult(
            new OutfitPreferenceCatalogSnapshot(10, [new(OutfitPreferenceKey.Create(["W1"]), ["W1"], OutfitPreferenceValue.Like, false, 2)]));
        public Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken ct) => Task.CompletedTask;
        public Task<SyncPullResponse> PullAsync(long after, CancellationToken ct) => Task.FromResult(new SyncPullResponse(after, []));
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken ct)
        { Pushes++; return Task.FromResult<IReadOnlyList<SyncOperationReceipt>>([]); }
    }
}
