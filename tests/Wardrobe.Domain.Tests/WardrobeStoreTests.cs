using Wardrobe.Domain;
using Wardrobe.Persistence;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class WardrobeStoreTests
{
    [Fact]
    public void SeedImportUsesOnlyPhotosPresentInTheProvidedLibrary()
    {
        var temporary = Directory.CreateTempSubdirectory("wardrobe-seed-check-").FullName;
        var photosRoot = Path.Combine(temporary, "photos");
        var firstItemPhotos = Path.Combine(photosRoot, "W001");
        Directory.CreateDirectory(firstItemPhotos);
        File.WriteAllBytes(Path.Combine(firstItemPhotos, "front.webp"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(firstItemPhotos, "label-01.jpg"), [4, 5, 6]);
        try
        {
            var store = new WardrobeStore(Path.Combine(temporary, "wardrobe.db"));
            store.Initialize();

            Assert.Equal(41, WardrobeSeedData.ImportInto(store, photosRoot));
            var items = store.GetAll();

            Assert.Equal(41, items.Count);
            Assert.Equal(2, items.Sum(item => item.Photos.Count));
            Assert.Equal(new[] { "W001/front.webp", "W001/label-01.jpg" }, items.Single(item => item.Id == "W001").Photos.Select(photo => photo.RelativePath));
            Assert.DoesNotContain(items, item => item.Id == "W016");
            Assert.All(items, item => Assert.Equal(Condition.Unknown, item.Condition));
        }
        finally
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
        }
    }

    [Fact]
    public void FirstBatchSeedContainsThePreparedWardrobe()
    {
        Assert.Equal(41, WardrobeSeedData.Items.Count);
        Assert.Contains(WardrobeSeedData.Items, item => item.Id == "W001");
        Assert.Contains(WardrobeSeedData.Items, item => item.Id == "W042");
        Assert.DoesNotContain(WardrobeSeedData.Items, item => item.Id == "W016");
    }

    [Fact]
    public void ItemRoundTripsWithEditableConditionAndPurchaseYear()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"wardrobe-{Guid.NewGuid():N}.db");
        try
        {
            var item = ClothingItem.Create("W900", "Camiseta");
            item.Brand = "Prueba";
            item.SetCategory("Camisa");
            item.SetCondition(Condition.Good);
            item.SetPurchaseYear(2024);
            item.AddPhoto(new ClothingPhoto("W900/front.jpg", PhotoRole.Front, "IMG_9000.HEIC", "202608_a/IMG_9000.HEIC"));

            var firstStore = new WardrobeStore(databasePath);
            firstStore.Initialize();
            firstStore.Save(item);

            var secondStore = new WardrobeStore(databasePath);
            secondStore.Initialize();
            var loaded = secondStore.GetById("W900");

            Assert.NotNull(loaded);
            Assert.Equal("Camisa", loaded!.Category);
            Assert.Equal(Condition.Good, loaded!.Condition);
            Assert.Equal(2024, loaded.PurchaseYear);
            Assert.Single(loaded.Photos);
            Assert.Equal("IMG_9000.HEIC", loaded.Photos[0].SourceFileName);
        }
        finally
        {
            if (File.Exists(databasePath)) File.Delete(databasePath);
        }
    }

    [Fact]
    public void DeleteRemovesItemAndItsPhotos()
    {
        var databasePath = Path.Combine(Path.GetTempPath(), $"wardrobe-{Guid.NewGuid():N}.db");
        try
        {
            var item = ClothingItem.Create("W901", "Pantalón");
            item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "W901/front.jpg"));

            var store = new WardrobeStore(databasePath);
            store.Initialize();
            store.Save(item);

            Assert.True(store.Delete("W901"));
            Assert.Null(store.GetById("W901"));
            Assert.False(store.Delete("W901"));
        }
        finally
        {
            if (File.Exists(databasePath)) File.Delete(databasePath);
        }
    }
}
