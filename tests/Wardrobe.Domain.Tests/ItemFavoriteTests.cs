using Microsoft.Data.Sqlite;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class ItemFavoriteTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "wardrobe-item-favorites-" + Guid.NewGuid().ToString("N"));
    private string DatabasePath => Path.Combine(_root, "wardrobe.db");

    private WardrobeStore OpenStore()
    {
        var store = new WardrobeStore(DatabasePath);
        store.Initialize();
        return store;
    }

    private static HashSet<string> Favorites(WardrobeStore store)
        => store.GetFavoriteItemIds();

    private static void SetFavorite(WardrobeStore store, string id, bool favorite)
        => store.SetItemFavorite(id, favorite);

    [Fact]
    public void FavoritesPersistAcrossReopeningAndRepeatedCallsAreIdempotent()
    {
        var store = OpenStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        store.Save(ClothingItem.Create("W902", "Pantalón"));
        Assert.Empty(Favorites(store));
        SetFavorite(store, "W901", true);
        SetFavorite(store, "W901", true);
        Assert.Equal("W901", Assert.Single(Favorites(OpenStore())));
        Favorites(store).Clear();
        Assert.Equal("W901", Assert.Single(Favorites(store)));
        SetFavorite(store, "W901", false);
        SetFavorite(store, "W901", false);
        Assert.Empty(Favorites(OpenStore()));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("")]
    [InlineData("W901' OR 1=1 --")]
    public void FavoritingMissingItemThrowsAndUnfavoritingIsHarmless(string id)
    {
        var store = OpenStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        SetFavorite(store, "W901", true);
        Assert.Throws<InvalidOperationException>(() => SetFavorite(store, id, true));
        SetFavorite(store, id, false);
        Assert.Equal("W901", Assert.Single(Favorites(store)));
    }

    [Fact]
    public void TrashHidesFavoriteAndRestoreRecoversItAcrossReopening()
    {
        var store = OpenStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        SetFavorite(store, "W901", true);
        Assert.True(store.Trash("W901"));
        var reopened = OpenStore();
        Assert.Empty(Favorites(reopened));
        Assert.Throws<InvalidOperationException>(() => SetFavorite(reopened, "W901", true));
        Assert.True(reopened.Restore("W901"));
        Assert.Equal("W901", Assert.Single(Favorites(OpenStore())));
    }

    [Fact]
    public void UnfavoritingTrashedItemPreventsFavoriteReturningOnRestore()
    {
        var store = OpenStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        SetFavorite(store, "W901", true);
        store.Trash("W901");
        SetFavorite(store, "W901", false);
        store.Restore("W901");
        Assert.Empty(Favorites(OpenStore()));
    }

    [Fact]
    public void PhysicalDeletionCascadesFavoriteWithoutAffectingOtherItems()
    {
        var store = OpenStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        store.Save(ClothingItem.Create("W902", "Pantalón"));
        SetFavorite(store, "W901", true);
        SetFavorite(store, "W902", true);
        Assert.True(store.Delete("W901"));
        store.Save(ClothingItem.Create("W901", "Camisa"));
        Assert.Equal("W902", Assert.Single(Favorites(OpenStore())));
    }

    [Fact]
    public void TogglingFavoritesPreservesCatalogAndSavingItemPreservesFavorite()
    {
        var store = OpenStore();
        var item = ClothingItem.Create("W901", "Camisa");
        item.Brand = "Marca";
        item.Notes = "Original";
        item.Price = 42m;
        item.Fit = "Regular";
        item.PrimaryColor = ColorFamily.White;
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "original/front.jpg"));
        store.Save(item);
        var outfit = store.SaveOutfit("Diario", [item.Id]);
        store.RecordWear(item.Id, new DateOnly(2026, 1, 1));
        SetFavorite(store, item.Id, true);
        SetFavorite(store, item.Id, false);
        SetFavorite(store, item.Id, true);
        var saved = store.GetById(item.Id)!;
        Assert.Equal("Original", saved.Notes);
        Assert.Equal("Marca", saved.Brand);
        Assert.Equal(42m, saved.Price);
        Assert.Equal("Regular", saved.Fit);
        Assert.Equal(ColorFamily.White, saved.PrimaryColor);
        AssertPhotoPreserved(saved);
        saved.Notes = "Edited";
        saved.Availability = Availability.Laundry;
        store.Save(saved);
        var reopened = OpenStore();
        Assert.Equal(item.Id, Assert.Single(Favorites(reopened)));
        Assert.Equal("Edited", reopened.GetById(item.Id)!.Notes);
        AssertPhotoPreserved(reopened.GetById(item.Id)!);
        Assert.Equal(outfit, Assert.Single(reopened.GetOutfits()).Id);
        Assert.Equal(new[] { item.Id }, reopened.GetOutfits().Single().ItemIds);
        Assert.Equal(new WearEntry(item.Id, new DateOnly(2026, 1, 1)), Assert.Single(reopened.GetWearHistory()));
    }

    [Fact]
    public void InitializeMigratesLegacyDatabaseIdempotentlyWithoutLosingItem()
    {
        Directory.CreateDirectory(_root);
        using (var connection = new SqliteConnection($"Data Source={DatabasePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE clothing_items (
                    id TEXT PRIMARY KEY, category TEXT NOT NULL, subcategory TEXT NULL,
                    brand TEXT NULL, model TEXT NULL, size TEXT NULL, materials TEXT NULL,
                    colors TEXT NULL, season TEXT NULL, uses TEXT NULL, price REAL NULL,
                    purchase_year INTEGER NULL, condition INTEGER NOT NULL, notes TEXT NULL);
                INSERT INTO clothing_items(id, category, condition, notes) VALUES ('W901', 'Camisa', 0, 'Legacy');
                """;
            command.ExecuteNonQuery();
        }
        var store = OpenStore();
        Assert.Empty(Favorites(store));
        SetFavorite(store, "W901", true);
        store.Initialize();
        var reopened = OpenStore();
        Assert.Equal("W901", Assert.Single(Favorites(reopened)));
        Assert.Equal("Legacy", reopened.GetById("W901")!.Notes);
    }

    [Fact]
    public void SnapshotPreservesActiveAndTrashedFavoritesIndependentlyOfSource()
    {
        var store = OpenStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        store.Save(ClothingItem.Create("W902", "Pantalón"));
        SetFavorite(store, "W901", true);
        SetFavorite(store, "W902", true);
        store.Trash("W902");
        var snapshotPath = Path.Combine(_root, "snapshot.db");
        store.CreateSnapshot(snapshotPath);
        SetFavorite(store, "W901", false);
        var snapshot = new WardrobeStore(snapshotPath);
        Assert.Equal("W901", Assert.Single(Favorites(snapshot)));
        snapshot.Restore("W902");
        Assert.True(Favorites(snapshot).SetEquals(["W901", "W902"]));
        Assert.Empty(Favorites(store));
    }

    private static void AssertPhotoPreserved(ClothingItem item)
    {
        var photo = Assert.Single(item.Photos);
        Assert.Equal("W901/front.jpg", photo.RelativePath);
        Assert.Equal(PhotoRole.Front, photo.Role);
        Assert.Equal("front.jpg", photo.SourceFileName);
        Assert.Equal("original/front.jpg", photo.SourceRelativePath);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
