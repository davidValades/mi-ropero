using Wardrobe.DesktopSync;
using Wardrobe.Domain;
using Wardrobe.Domain.Tests.Fakes;
using Wardrobe.Persistence;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class InitialMigrationServiceTests
{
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
