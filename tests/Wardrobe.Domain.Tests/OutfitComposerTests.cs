using Wardrobe.Domain;
using Wardrobe.Persistence;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitComposerTests
{
    private static ClothingItem Item(string id, string category)
    { var item = ClothingItem.Create(id, category); item.Colors = "Blanco"; return item; }

    private static ClothingItem ColoredItem(string id, string category, ColorFamily color)
    {
        var item = ClothingItem.Create(id, category);
        item.PrimaryColor = color;
        return item;
    }

    [Fact]
    public void ChangingOnePieceKeepsEveryOtherSelection()
    {
        ClothingItem[] clothes = [Item("T1", "Camisa"), Item("T2", "Camiseta"), Item("P1", "Chino"), Item("S1", "Zapatos")];
        var draft = new OutfitComposer(clothes, "P1");
        Assert.True(draft.Change(CategoryGroup.Tops));
        Assert.Equal("T2", draft.Selected(CategoryGroup.Tops)!.Id);
        Assert.Equal("P1", draft.Selected(CategoryGroup.Bottoms)!.Id);
        Assert.Equal("S1", draft.Selected(CategoryGroup.Footwear)!.Id);
        Assert.False(draft.Change(CategoryGroup.Bottoms));
    }

    [Fact]
    public void GreenShirtRanksBottomsByClearColorHarmony()
    {
        var shirt = ColoredItem("T1", "Camisa", ColorFamily.Green);
        var neutral = ColoredItem("P4", "Chino", ColorFamily.Beige);
        var analogous = ColoredItem("P1", "Chino", ColorFamily.Navy);
        var monochromatic = ColoredItem("P9", "Chino", ColorFamily.Green);
        var accent = ColoredItem("P2", "Chino", ColorFamily.Burgundy);
        var draft = new OutfitComposer([shirt, neutral, analogous, monochromatic, accent], null);

        draft.Choose(CategoryGroup.Tops, shirt.Id);

        var ranked = draft.RecommendedCandidates(CategoryGroup.Bottoms);

        Assert.Equal(new[] { "P4", "P9", "P1", "P2" }, ranked.Select(candidate => candidate.Item.Id));
        Assert.Equal(new[] { "Neutro equilibrado", "Monocromática", "Análoga", "Acento / complementaria" },
            ranked.Select(candidate => candidate.HarmonyLabel));
    }

    [Fact]
    public void LocksProtectManualChangesAndShuffleDoesNotAddAnUnchosenJacket()
    {
        ClothingItem[] clothes = [Item("T1", "Camisa"), Item("T2", "Camiseta"), Item("P1", "Chino"), Item("J1", "Chaqueta")];
        var draft = new OutfitComposer(clothes, "P1");
        Assert.Throws<InvalidOperationException>(() => draft.Choose(CategoryGroup.Bottoms, null));
        Assert.Equal(1, draft.ChangeUnlocked());
        Assert.Null(draft.Selected(CategoryGroup.Outerwear));
        Assert.Equal(new[] { CategoryGroup.Footwear }, draft.Build().MissingGroups);
    }

    [Fact]
    public void CannotChooseUnavailableWrongCategoryOrUnknownGarments()
    {
        var dirty = Item("T2", "Camiseta"); dirty.Availability = Availability.Laundry;
        ClothingItem[] clothes = [Item("T1", "Camisa"), dirty, Item("P1", "Chino")];
        var draft = new OutfitComposer(clothes, "P1");
        Assert.Throws<ArgumentException>(() => draft.Choose(CategoryGroup.Tops, "T2"));
        Assert.Throws<ArgumentException>(() => draft.Choose(CategoryGroup.Tops, "P1"));
        Assert.Throws<ArgumentException>(() => draft.Choose(CategoryGroup.Tops, "missing"));
        Assert.Equal("T1", draft.Selected(CategoryGroup.Tops)!.Id);
        Assert.False(draft.Change(CategoryGroup.Tops));
    }

    [Fact]
    public void EmptyWardrobeReportsMissingPiecesWithoutInventingAnything()
    {
        var draft = new OutfitComposer([], "missing");
        Assert.Empty(draft.Build().Items);
        Assert.Equal(new[] { CategoryGroup.Tops, CategoryGroup.Bottoms, CategoryGroup.Footwear }, draft.Build().MissingGroups);
        Assert.Equal(0, draft.ChangeUnlocked());
    }

    [Fact]
    public void FitMigrationKeepsExistingMetadataAndPersistsOptionalFit()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-fit-").FullName;
        var path = Path.Combine(root, "wardrobe.db");
        var store = new WardrobeStore(path); store.Initialize();
        var item = Item("P1", "Chino"); item.Size = "42"; item.Materials = "Algodón";
        store.Save(item);
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=" + path))
        {
            connection.Open(); using var command = connection.CreateCommand();
            command.CommandText = "ALTER TABLE clothing_items DROP COLUMN fit"; command.ExecuteNonQuery();
        }
        store.Initialize(); store.Initialize();
        var migrated = store.GetById("P1")!;
        Assert.Equal("42", migrated.Size); Assert.Equal("Algodón", migrated.Materials); Assert.Null(migrated.Fit);
        migrated.Fit = "Recto"; store.Save(migrated);
        Assert.Equal("Recto", new WardrobeStore(path).GetById("P1")!.Fit);
        migrated.Fit = null; store.Save(migrated);
        Assert.Null(new WardrobeStore(path).GetById("P1")!.Fit);
    }

    [Fact]
    public void RefreshKeepsValidLocksAndOnlyRemovesPiecesThatStoppedBeingAvailable()
    {
        var draft = new OutfitComposer([Item("P1", "Chino"), Item("T1", "Camisa"), Item("S1", "Zapatos")], "P1");
        draft.SetLocked(CategoryGroup.Footwear, true);
        var dirty = Item("S1", "Zapatos"); dirty.Availability = Availability.Laundry;
        Assert.Equal(1, draft.RefreshWardrobe([Item("P1", "Chino"), Item("T1", "Camisa"), dirty, Item("J1", "Chaqueta")]));
        Assert.True(draft.IsLocked(CategoryGroup.Bottoms));
        Assert.Equal("P1", draft.Selected(CategoryGroup.Bottoms)!.Id);
        Assert.False(draft.IsLocked(CategoryGroup.Footwear));
        Assert.Null(draft.Selected(CategoryGroup.Footwear));
        Assert.Equal("J1", draft.Candidates(CategoryGroup.Outerwear).Single().Id);
        Assert.Null(draft.Selected(CategoryGroup.Outerwear));
    }
}
