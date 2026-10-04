using Wardrobe.Domain;
using Wardrobe.Persistence;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class OutfitComposerTests
{
    [Fact]
    public void SwimwearIsTheFixedBaseAndOnlyNeedsATopAndCasualFootwear()
    {
        var swimsuit = ColoredItem("B1", "Bañador", ColorFamily.Navy);
        var draft = new OutfitComposer([swimsuit, Item("T1", "Camiseta"), Item("S1", "Zapatillas"),
            Item("P1", "Chino"), Item("J1", "Chaqueta")], "B1");

        Assert.True(draft.IsLocked(OutfitSlot.Swimwear));
        Assert.True(draft.Build().IsComplete);
        Assert.Equal(new[] { "B1", "S1", "T1" }, draft.Build().Items.Select(item => item.Id).Order());
        Assert.Throws<InvalidOperationException>(() => draft.Choose(OutfitSlot.Swimwear, null));
        draft.ChangeUnlocked();
        Assert.DoesNotContain(draft.Build().Items, item => item.Id is "P1" or "J1");
    }

    [Fact]
    public void SwimwearDoesNotSuggestFormalShoesOrWinterTops()
    {
        var winterShirt = Item("T2", "Camisa"); winterShirt.Season = "Invierno";
        var formalShirt = Item("T3", "Camisa"); formalShirt.Uses = "Formal, traje";
        var draft = new OutfitComposer([Item("B1", "Bañador"), Item("T1", "Polo"), winterShirt,
            formalShirt, Item("T4", "Jersey"), Item("S1", "Sandalias"), Item("S2", "Zapatos"),
            Item("S3", "Botas")], "B1");

        Assert.Equal(new[] { "T1" }, draft.Candidates(OutfitSlot.Base).Select(item => item.Id));
        Assert.Equal(new[] { "S1" }, draft.Candidates(OutfitSlot.Footwear).Select(item => item.Id));
    }

    [Fact]
    public void SwimwearCanUseAnInformalShirt()
    {
        var shirt = Item("T1", "Camisa"); shirt.Uses = "Informal";
        var draft = new OutfitComposer([Item("B1", "Bañador"), shirt], "B1");
        Assert.Equal("T1", Assert.Single(draft.Candidates(OutfitSlot.Base)).Id);
    }

    [Fact]
    public void SwimwearCanUseATopMarkedForSummerAndWinter()
    {
        var shirt = Item("T1", "Camisa"); shirt.Season = "Verano / invierno";
        var draft = new OutfitComposer([Item("B1", "Bañador"), shirt], "B1");
        Assert.Equal("T1", Assert.Single(draft.Candidates(OutfitSlot.Base)).Id);
    }

    [Fact]
    public void SwimwearWithNoCasualFootwearReportsOnlyTheMissingFootwear()
    {
        var draft = new OutfitComposer([Item("B1", "Bañador"), Item("T1", "Camiseta"),
            Item("S1", "Zapatos")], "B1");
        Assert.Equal(new[] { OutfitSlot.Footwear }, draft.Build().MissingGroups);
        Assert.False(draft.Build().IsComplete);
    }

    [Fact]
    public void RefreshPreservesASwimwearBaseAndItsCasualContext()
    {
        var clothes = new[] { Item("B1", "Bañador"), Item("T1", "Camiseta"), Item("S1", "Zapatillas") };
        var draft = new OutfitComposer(clothes, "B1");
        Assert.Equal(0, draft.RefreshWardrobe(clothes));
        Assert.True(draft.IsLocked(OutfitSlot.Swimwear));
        Assert.True(draft.Build().IsComplete);
    }

    private static ClothingItem Item(string id, string category)
    { var item = ClothingItem.Create(id, category); item.SetStyleProfile(GarmentStyleProfile.Casual); item.Colors = "Blanco"; return item; }

    private static ClothingItem ColoredItem(string id, string category, ColorFamily color)
    {
        var item = ClothingItem.Create(id, category);
        item.SetStyleProfile(GarmentStyleProfile.Casual);
        item.PrimaryColor = color;
        return item;
    }

    [Fact]
    public void ChangingOnePieceKeepsEveryOtherSelection()
    {
        ClothingItem[] clothes = [Item("T1", "Camisa"), Item("T2", "Camiseta"), Item("P1", "Chino"), Item("S1", "Zapatos")];
        var draft = new OutfitComposer(clothes, "P1");
        Assert.True(draft.Change(OutfitSlot.Base));
        Assert.Equal("T2", draft.Selected(OutfitSlot.Base)!.Id);
        Assert.Equal("P1", draft.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.Equal("S1", draft.Selected(OutfitSlot.Footwear)!.Id);
        Assert.False(draft.Change(OutfitSlot.Bottoms));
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

        draft.Choose(OutfitSlot.Base, shirt.Id);

        var ranked = draft.RecommendedCandidates(OutfitSlot.Bottoms);

        Assert.Equal(new[] { "P4", "P9", "P1", "P2" }, ranked.Select(candidate => candidate.Item.Id));
        Assert.Equal(new[] { "Neutro equilibrado", "Monocromática", "Análoga", "Acento / complementaria" },
            ranked.Select(candidate => candidate.HarmonyLabel));
    }

    [Fact]
    public void LocksProtectManualChangesAndShuffleDoesNotAddAnUnchosenJacket()
    {
        ClothingItem[] clothes = [Item("T1", "Camisa"), Item("T2", "Camiseta"), Item("P1", "Chino"), Item("J1", "Chaqueta")];
        var draft = new OutfitComposer(clothes, "P1");
        Assert.Throws<InvalidOperationException>(() => draft.Choose(OutfitSlot.Bottoms, null));
        Assert.Equal(1, draft.ChangeUnlocked());
        Assert.Null(draft.Selected(OutfitSlot.Outerwear));
        Assert.Equal(new[] { OutfitSlot.Footwear }, draft.Build().MissingGroups);
    }

    [Fact]
    public void CannotChooseUnavailableWrongCategoryOrUnknownGarments()
    {
        var dirty = Item("T2", "Camiseta"); dirty.Availability = Availability.Laundry;
        ClothingItem[] clothes = [Item("T1", "Camisa"), dirty, Item("P1", "Chino")];
        var draft = new OutfitComposer(clothes, "P1");
        Assert.Throws<ArgumentException>(() => draft.Choose(OutfitSlot.Base, "T2"));
        Assert.Throws<ArgumentException>(() => draft.Choose(OutfitSlot.Base, "P1"));
        Assert.Throws<ArgumentException>(() => draft.Choose(OutfitSlot.Base, "missing"));
        Assert.Equal("T1", draft.Selected(OutfitSlot.Base)!.Id);
        Assert.False(draft.Change(OutfitSlot.Base));
    }

    [Fact]
    public void EmptyWardrobeReportsMissingPiecesWithoutInventingAnything()
    {
        var draft = new OutfitComposer([], "missing");
        Assert.Empty(draft.Build().Items);
        Assert.Equal(new[] { OutfitSlot.Base, OutfitSlot.Bottoms, OutfitSlot.Footwear }, draft.Build().MissingGroups);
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
        draft.SetLocked(OutfitSlot.Footwear, true);
        var dirty = Item("S1", "Zapatos"); dirty.Availability = Availability.Laundry;
        Assert.Equal(1, draft.RefreshWardrobe([Item("P1", "Chino"), Item("T1", "Camisa"), dirty, Item("J1", "Chaqueta")]));
        Assert.True(draft.IsLocked(OutfitSlot.Bottoms));
        Assert.Equal("P1", draft.Selected(OutfitSlot.Bottoms)!.Id);
        Assert.False(draft.IsLocked(OutfitSlot.Footwear));
        Assert.Null(draft.Selected(OutfitSlot.Footwear));
        Assert.Equal("J1", draft.Candidates(OutfitSlot.Outerwear).Single().Id);
        Assert.Null(draft.Selected(OutfitSlot.Outerwear));
    }
}
