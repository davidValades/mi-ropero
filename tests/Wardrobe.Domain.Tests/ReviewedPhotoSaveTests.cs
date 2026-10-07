using Microsoft.Data.Sqlite;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Wardrobe.App;
using Wardrobe.Domain;
using Wardrobe.Media;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Photos;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class ReviewedPhotoSaveTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wardrobe-reviewed-save-").FullName;
    private string Source(string name)
    {
        var path = Path.Combine(_root, name + ".png");
        using var image = new Image<Rgba32>(80, 100, new Rgba32(190, 170, 150));
        image.SaveAsPng(path);
        return path;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SessionPublishesOneUpsertOrRollsBackEveryPhoto(bool failSave)
    {
        var database = Path.Combine(_root, "wardrobe.db");
        var store = new WardrobeStore(database);
        store.Initialize();
        var item = ClothingItem.Create("W901", "Camisa");
        store.Save(item);
        var paths = new[] { Source("front"), Source("label") };
        var beforeHashes = paths.Select(StudioPublicationService.Hash).ToArray();
        var prepared = new GarmentPhotoPreparation().Prepare(item.Id, Path.Combine(_root, "stage"), paths, item.Photos);
        var reviewed = prepared.Select(photo => new ReviewedGarmentPhoto(photo)).ToArray();
        var photos = Path.Combine(_root, "photos");
        if (failSave)
        {
            using var connection = new SqliteConnection("Data Source=" + database + ";Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail_photo_save BEFORE UPDATE ON clothing_items BEGIN SELECT RAISE(ABORT, 'synthetic save failure'); END;";
            command.ExecuteNonQuery();
            Assert.Throws<SqliteException>(() => GarmentSaveService.SaveReviewed(store, item, photos, reviewed));
            Assert.Empty(item.Photos);
            Assert.Empty(Assert.Single(store.GetAll()).Photos);
            Assert.Single(store.GetPendingSyncOperations());
            Assert.Empty(Directory.EnumerateFiles(photos, "*.webp", SearchOption.AllDirectories));
        }
        else
        {
            Assert.Equal(2, GarmentSaveService.SaveReviewed(store, item, photos, reviewed));
            Assert.Equal(2, Assert.Single(store.GetAll()).Photos.Count);
            Assert.Equal(2, store.GetPendingSyncOperations().Count);
            foreach (var photo in prepared)
                Assert.Equal(StudioApprovalStatus.Approved, new StudioApprovalStore(photos).GetStatus(photo.Imported.Photo.RelativePath, photo.CandidateSha256));
        }
        Assert.Equal(beforeHashes, paths.Select(StudioPublicationService.Hash).ToArray());
    }

    [Fact]
    public void LabelIsFramedWithoutSegmentationAndChangedSourceCannotApply()
    {
        var source = Source("label");
        var photo = Assert.Single(new GarmentPhotoPreparation().Prepare("W901", Path.Combine(_root, "stage"), new[] { source }, Array.Empty<ClothingPhoto>()));
        Assert.Equal(PhotoRole.Label, photo.Imported.Photo.Role);
        Assert.Equal(StudioProcessingMode.FrameOnly, photo.Mode);
        using var output = Image.Load<Rgba32>(photo.CandidatePath);
        Assert.InRange(output[600, 750].R, (byte)185, (byte)195);
        File.AppendAllText(source, "changed");
        Assert.Throws<IOException>(() => photo.Validate());
    }

    public void Dispose() => Directory.Delete(_root, true);
}
