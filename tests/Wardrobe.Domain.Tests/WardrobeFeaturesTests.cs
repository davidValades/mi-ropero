using System.IO.Compression;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class WardrobeFeaturesTests
{
    private static (WardrobeStore Store, string Root) CreateStore()
    {
        var root = Path.Combine(Path.GetTempPath(), "wardrobe-features-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"));
        store.Initialize();
        return (store, root);
    }

    [Fact]
    public void NewMetadataSurvivesReopening()
    {
        var (store, root) = CreateStore();
        var item = ClothingItem.Create("W901", "Camisa");
        item.Availability = Availability.Repair;
        item.SleeveLength = SleeveLength.Long;
        item.Season = "Invierno";
        store.Save(item);
        var reopened = new WardrobeStore(Path.Combine(root, "wardrobe.db"));
        reopened.Initialize();
        var saved = reopened.GetById("W901")!;
        Assert.Equal(Availability.Repair, saved.Availability);
        Assert.Equal(SleeveLength.Long, saved.SleeveLength);
        Assert.Equal("Invierno", saved.Season);
    }

    [Fact]
    public void WearIsUniquePerDayAndCanBeUndone()
    {
        var (_, root) = CreateStore();
        var clock = new DesktopWearLookSyncTests.UsageClock();
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"), clock);
        var item = ClothingItem.Create("W901", "Camisa");
        item.Price = 60m;
        store.Save(item);
        var day = new DateOnly(2026, 1, 5);
        Assert.True(store.RecordWear(item.Id, day));
        Assert.False(store.RecordWear(item.Id, day));
        clock.Advance(TimeSpan.FromHours(96));
        store.RecordWear(item.Id, day.AddDays(1));
        var stats = store.GetWearStats(item);
        Assert.Equal(2, stats.Count);
        Assert.Equal(30m, stats.CostPerWear);
        Assert.Equal(day.AddDays(1), stats.LastWorn);
        Assert.True(store.RemoveWear(item.Id, day));
        Assert.Equal(60m, store.GetWearStats(item).CostPerWear);
        Assert.Single(store.GetWearHistory());
    }

    [Fact]
    public void TrashPreservesPhotosFavoritesAndHistoryAndDoesNotReseed()
    {
        var (store, root) = CreateStore();
        var item = ClothingItem.Create("W001", "Camisa");
        item.AddPhoto(new ClothingPhoto("W001/front.jpg", PhotoRole.Front, "front.jpg", "front.jpg"));
        store.Save(item);
        store.RecordWear(item.Id, new DateOnly(2026, 1, 1));
        var favorite = store.SaveOutfit("Mi favorito", [item.Id]);
        Assert.True(store.Trash(item.Id));
        Assert.Null(store.GetById(item.Id));
        Assert.Empty(store.GetAll());
        Assert.Single(store.GetTrash().Single().Photos);
        WardrobeSeedData.ImportInto(store, root);
        Assert.Null(store.GetById(item.Id));
        Assert.Equal(favorite, store.GetOutfits().Single().Id);
        Assert.True(store.Restore(item.Id));
        Assert.Single(store.GetById(item.Id)!.Photos);
        Assert.Equal(1, store.GetWearStats(item).Count);
        Assert.False(store.Restore(item.Id));
    }

    [Fact]
    public void FavoritesValidateNameAndIdsAndPersistInOrder()
    {
        var (store, root) = CreateStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        store.Save(ClothingItem.Create("W902", "Pantalón"));
        Assert.Throws<ArgumentException>(() => store.SaveOutfit(" ", ["W901"]));
        Assert.Throws<ArgumentException>(() => store.SaveOutfit("Sin prendas", []));
        Assert.Throws<InvalidOperationException>(() => store.SaveOutfit("Inválido", ["W999"]));
        var id = store.SaveOutfit(" Oficina ", ["W902", "W901", "W902"]);
        var saved = new WardrobeStore(Path.Combine(root, "wardrobe.db")).GetOutfits().Single();
        Assert.Equal("Oficina", saved.Name);
        Assert.Equal(new[] { "W902", "W901" }, saved.ItemIds);
        Assert.True(store.DeleteOutfit(id));
        Assert.Empty(store.GetOutfits());
    }

    [Fact]
    public void OutfitsHaveOneItemPerSlotAndNeverRecommendUnavailableClothing()
    {
        var pants = ClothingItem.Create("W901", "Pantalón"); pants.Colors = "Verde";
        var top = ClothingItem.Create("W902", "Camisa"); top.Colors = "Blanco";
        var shoes = ClothingItem.Create("W903", "Zapatillas"); shoes.Colors = "Blanco";
        var dirty = ClothingItem.Create("W904", "Camiseta"); dirty.Availability = Availability.Laundry;
        var jacket = ClothingItem.Create("W905", "Chaqueta"); jacket.Colors = "Beige";
        ClothingItem[] wardrobe = [pants, top, shoes, dirty, jacket];
        foreach (var item in wardrobe) item.SetStyleProfile(GarmentStyleProfile.Casual);
        Assert.DoesNotContain(OutfitRecommendationEngine.GetFor(pants, wardrobe), x => x.Item.Id == dirty.Id);
        var outfit = CompleteOutfitEngine.GetFor(pants, wardrobe).First();
        Assert.True(outfit.IsComplete);
        Assert.Equal(3, outfit.Items.Count);
        Assert.Contains(pants, outfit.Items);
        Assert.DoesNotContain(dirty, outfit.Items);
        Assert.Equal(3, outfit.Items.Select(x => GarmentTaxonomy.GroupFor(x.Category)).Distinct().Count());
        Assert.DoesNotContain(outfit.Items, i => i.Id == jacket.Id);
        pants.Availability = Availability.Retired;
        Assert.Empty(CompleteOutfitEngine.GetFor(pants, wardrobe));
    }

    [Fact]
    public void PartialOutfitIsMarkedIncompleteInsteadOfInventingItems()
    {
        var top = ClothingItem.Create("W901", "Camisa");
        var outfit = Assert.Single(CompleteOutfitEngine.GetFor(top, [top]));
        Assert.False(outfit.IsComplete);
        Assert.Single(outfit.Items);
        Assert.Contains(OutfitSlot.Footwear, outfit.MissingGroups);
    }

    [Fact]
    public void FiltersCombineAllCriteriaAndIgnoreAccentsInText()
    {
        var item = ClothingItem.Create("W901", "Camisa");
        item.Colors = "Blanco"; item.Season = "Verano"; item.Uses = "Oficina, diario";
        item.Brand = "Málaga"; item.SleeveLength = SleeveLength.Long;
        var filter = new CatalogFilter(Query: "malaga", Category: "Camisa", Color: ColorFamily.White,
            Season: "Verano", Occasion: "oficina", Sleeve: SleeveLength.Long, Availability: Availability.Available);
        Assert.True(filter.Matches(item));
        Assert.False((filter with { Season = "Invierno" }).Matches(item));
        Assert.False((filter with { Availability = Availability.Laundry }).Matches(item));
        Assert.False((filter with { Color = ColorFamily.Green }).Matches(item));
    }

    [Fact]
    public void RemovedFavoriteCanBeRestoredWithTrashedMembers()
    {
        var (store, _) = CreateStore();
        store.Save(ClothingItem.Create("W901", "Camisa"));
        var id = store.SaveOutfit("Favorito", ["W901"]);
        var favorite = store.GetOutfits().Single();
        store.Trash("W901");
        store.DeleteOutfit(id);
        store.RestoreOutfit(favorite);
        var restored = store.GetOutfits().Single();
        Assert.Equal(id, restored.Id);
        Assert.Equal("Favorito", restored.Name);
        Assert.Equal(new[] { "W901" }, restored.ItemIds);
        Assert.Null(store.GetById("W901"));
    }

    [Fact]
    public void OutfitWearIsAtomicAndRejectsUnavailableOrTrashedMembers()
    {
        var (store, _) = CreateStore();
        var first = ClothingItem.Create("W901", "Camisa");
        var second = ClothingItem.Create("W902", "Pantalón");
        store.Save(first); store.Save(second);
        var id = store.SaveOutfit("Diario", [first.Id, second.Id]);
        var day = new DateOnly(2026, 1, 2);
        second.Availability = Availability.Laundry; store.Save(second);
        Assert.Throws<InvalidOperationException>(() => store.RecordOutfitWear(id, day));
        Assert.Empty(store.GetWearHistory());
        second.Availability = Availability.Available; store.Save(second);
        Assert.Equal(2, store.RecordOutfitWear(id, day));
        Assert.Equal(0, store.RecordOutfitWear(id, day));
        store.Trash(first.Id);
        Assert.Throws<InvalidOperationException>(() => store.RecordOutfitWear(id, day.AddDays(1)));
        Assert.Equal(2, store.GetWearHistory().Count);
    }

    [Fact]
    public void BackupDoesNotPublishSuccessWhenReferencedPhotoIsEntirelyMissing()
    {
        var (store, root) = CreateStore();
        var photos = Path.Combine(root, "photos");
        Directory.CreateDirectory(photos);
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "front.jpg"));
        store.Save(item);
        var backups = Path.Combine(root, "backups");
        Assert.Throws<IOException>(() => WardrobeBackup.Create(store, photos, backups));
        Assert.Empty(Directory.EnumerateFiles(backups));
    }

    [Fact]
    public void BackupContainsReopenableCatalogAndBothPhotoVersions()
    {
        var (store, root) = CreateStore();
        var photos = Path.Combine(root, "photos");
        Directory.CreateDirectory(Path.Combine(photos, "W901", "studio"));
        File.WriteAllText(Path.Combine(photos, "W901", "front.jpg"), "original-fixture");
        File.WriteAllText(Path.Combine(photos, "W901", "studio", "front.jpg"), "studio-fixture");
        var item = ClothingItem.Create("W901", "Camisa");
        item.AddPhoto(new ClothingPhoto("W901/front.jpg", PhotoRole.Front, "front.jpg", "front.jpg"));
        store.Save(item);
        var zip = WardrobeBackup.Create(store, photos, Path.Combine(root, "backups"));
        using (var archive = ZipFile.OpenRead(zip))
        {
            Assert.NotNull(archive.GetEntry("wardrobe.db"));
            Assert.NotNull(archive.GetEntry("photos/W901/front.jpg"));
            Assert.NotNull(archive.GetEntry("photos/W901/studio/front.jpg"));
        }
        var restore = Path.Combine(root, "restore");
        ZipFile.ExtractToDirectory(zip, restore);
        Assert.Single(new WardrobeStore(Path.Combine(restore, "wardrobe.db")).GetAll());
    }
}
