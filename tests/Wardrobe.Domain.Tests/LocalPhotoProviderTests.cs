using Wardrobe.Contracts;
using Wardrobe.DesktopSync;
using Wardrobe.Domain;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class LocalPhotoProviderTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyStudioPhotosAreUploadedEvenWhenTheOriginalIsMissing(bool hasOriginal)
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photos = Path.Combine(root, "photos");
        var studio = Path.Combine(photos, "W901", "studio", "front.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(studio)!);
        byte[] approved = [1, 2, 3, 4];
        File.WriteAllBytes(studio, approved);
        if (hasOriginal) File.WriteAllBytes(Path.Combine(photos, "W901", "front.jpg"), [5, 6, 7, 8]);
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg"));
        store.Save(item);

        var pending = Assert.Single(store.GetPendingSyncOperations());
        var legacy = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(pending.Operation.PayloadJson);
        legacy = legacy with { Photos = legacy.Photos.Select(photo => photo with {
            SourceSha256 = new string('a', 64), SourceBytes = 999, SourceContentType = "image/jpeg"
        }).ToArray() };
        pending = pending with { Operation = pending.Operation with { PayloadJson = CatalogSnapshotMapper.Serialize(legacy) } };
        var prepared = await new LocalPhotoProvider(photos).PrepareAsync(pending, CancellationToken.None);
        try
        {
            var upload = Assert.Single(prepared.MediaUploads);
            using var bytes = new MemoryStream();
            await upload.Content.CopyToAsync(bytes);
            Assert.Equal(approved, bytes.ToArray());
            var photo = Assert.Single(CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(prepared.Operation.PayloadJson).Photos);
            Assert.Equal(upload.Sha256, photo.Sha256);
            Assert.Null(photo.SourceSha256);
            Assert.Null(photo.SourceBytes);
            Assert.Null(photo.SourceContentType);
        }
        finally { foreach (var media in prepared.MediaUploads) await media.Content.DisposeAsync(); }
    }

    [Fact]
    public async Task MissingStudioPhotoStopsSyncInsteadOfUploadingTheOriginal()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var photos = Path.Combine(root, "photos");
        Directory.CreateDirectory(Path.Combine(photos, "W901"));
        File.WriteAllBytes(Path.Combine(photos, "W901", "front.jpg"), [5, 6, 7, 8]);
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg"));
        store.Save(item);

        await Assert.ThrowsAsync<IOException>(() => new LocalPhotoProvider(photos).PrepareAsync(
            Assert.Single(store.GetPendingSyncOperations()), CancellationToken.None));
        Assert.Single(store.GetPendingSyncOperations());
    }
}
