using Wardrobe.DesktopSync;
using Wardrobe.Domain;
using Wardrobe.Domain.Tests.Fakes;
using Wardrobe.Persistence;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class InitialMigrationServiceTests
{
    [Fact]
    public async Task MigrationRetryAfterReopeningDoesNotRequeueAlreadyAcknowledgedGarments()
    {
        var (service, store, cloud, original, _) = CreateMigration(includePhotos: true);
        for (var index = 0; index < 113; index++) store.Save(ClothingItem.Create($"W{index:000}", "Camisa"));
        cloud.FailPushCallOnce = 2;
        await Assert.ThrowsAsync<HttpRequestException>(() => service.MigrateAsync(null, CancellationToken.None));
        Assert.Equal(14, store.GetPendingSyncOperations().Count);
        var photosRoot = Path.GetDirectoryName(Path.GetDirectoryName(original))!;
        var root = Path.GetDirectoryName(photosRoot)!;
        var reopened = new WardrobeStore(Path.Combine(root, "wardrobe.db"));
        reopened.Initialize();
        var coordinator = new DesktopSyncCoordinator(reopened, cloud, new LocalPhotoProvider(photosRoot), new RemoteChangeApplier(reopened), TimeProvider.System);
        var resumed = new InitialMigrationService(reopened, photosRoot, Path.Combine(root, "backups"), coordinator, cloud, TimeProvider.System);
        var report = await resumed.MigrateAsync(null, CancellationToken.None);
        Assert.True(report.Verified);
        Assert.Equal(114, cloud.AcceptedOperationIds.Count);
        Assert.Empty(reopened.GetPendingSyncOperations());
        Assert.Single(Directory.GetFiles(Path.Combine(root, "backups"), "*.zip"));
    }

    [Fact]
    public async Task MigrationReportsPhotoTransferBeforeCatalogAcknowledgement()
    {
        var (service, _, _, _, _) = CreateMigration(includePhotos: true);
        var updates = new List<MigrationProgress>();
        await service.MigrateAsync(new CapturedProgress(updates), CancellationToken.None);
        Assert.Contains(updates, update => update.Stage.StartsWith("Enviando foto", StringComparison.Ordinal));
        Assert.Contains(updates, update => update.Stage == "Cambios confirmados" && update.Completed == update.Total && update.Total > 0);
        Assert.Contains(updates, update => update.Stage == "Cambios confirmados" && update.BytesProcessed == 4);
    }

    private sealed class CapturedProgress(List<MigrationProgress> updates) : IProgress<MigrationProgress>
    {
        public void Report(MigrationProgress value) => updates.Add(value);
    }

    [Fact]
    public async Task MigrationStopsBeforeNetworkWhenAReferencedPhotoIsMissing()
    {
        var (service, store, client, _, _) = CreateMigration(includePhotos: false);

        await Assert.ThrowsAsync<IOException>(() => service.MigrateAsync(null, CancellationToken.None));

        Assert.Empty(client.Calls);
        Assert.False(store.GetLocalSyncState().MigrationCompleted);
    }

    [Fact]
    public async Task SuccessfulMigrationKeepsLocalFilesAndMarksCompletionOnlyAfterVerification()
    {
        var (service, store, _, original, studio) = CreateMigration(includePhotos: true);

        var report = await service.MigrateAsync(null, CancellationToken.None);

        Assert.True(report.Verified);
        Assert.True(File.Exists(original));
        Assert.True(File.Exists(studio));
        Assert.True(File.Exists(report.BackupPath));
        Assert.True(store.GetLocalSyncState().MigrationCompleted);
    }

    private static (InitialMigrationService Service, WardrobeStore Store, RecordingMigrationCloudClient Client, string Original, string Studio)
        CreateMigration(bool includePhotos)
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photosRoot = Path.Combine(root, "photos");
        var original = Path.Combine(photosRoot, "W901", "front.jpg");
        var studio = Path.Combine(photosRoot, "W901", "studio", "front.jpg");
        Directory.CreateDirectory(photosRoot);
        if (includePhotos)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
            File.WriteAllBytes(original, [0xFF, 0xD8, 0xFF, 0xD9]);
            File.WriteAllBytes(studio, [0xFF, 0xD8, 0xFF, 0xD9]);
        }

        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg"));
        store.Save(item);
        var client = new RecordingMigrationCloudClient();
        var coordinator = new DesktopSyncCoordinator(
            store,
            client,
            new LocalPhotoProvider(photosRoot),
            new RemoteChangeApplier(store),
            TimeProvider.System);
        var service = new InitialMigrationService(
            store,
            photosRoot,
            Path.Combine(root, "backups"),
            coordinator,
            client,
            TimeProvider.System);
        return (service, store, client, original, studio);
    }
}
