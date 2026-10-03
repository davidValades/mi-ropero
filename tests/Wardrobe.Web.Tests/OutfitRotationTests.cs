using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitRotationTests
{
    private static GarmentSnapshot Item(string id, string category, ColorFamily color,
        GarmentStyleProfile style = GarmentStyleProfile.Casual) => new(
        id, category, null, null, id, null, null, null, color.ToString(), color, null,
        "Todo el año", null, null, null, Condition.New, Availability.Available,
        SleeveLength.Unknown, null, false, null, 0, [], style);

    private static LocalWardrobeState Catalog(ColorFamily color = ColorFamily.White) => LocalWardrobeState.Empty with
    {
        Garments = Enumerable.Range(1, 5).Select(n => Item($"T{n:00}", "Camiseta", color))
            .Append(Item("P", "Vaquero", ColorFamily.Navy))
            .Append(Item("S", "Zapatillas", ColorFamily.Cream)).ToDictionary(i => i.Id)
    };

    private static OutfitEditorSession Start(LocalWardrobeState catalog, PaletteIntent mode = PaletteIntent.Balanced)
    {
        var session = OutfitEditorSession.Create(catalog, "P");
        session.Choose(CategoryGroup.Tops, "T01");
        session.SelectVariationStyle(mode);
        session.SetChangeSelected(CategoryGroup.Tops, true);
        return session;
    }

    [Theory]
    [InlineData(PaletteIntent.Balanced, ColorFamily.White)]
    [InlineData(PaletteIntent.Related, ColorFamily.LightBlue)]
    [InlineData(PaletteIntent.Accent, ColorFamily.Mustard)]
    public void RotationVisitsFiveEquivalentTopsBeforeRepeating(PaletteIntent mode, ColorFamily color)
    {
        var session = Start(Catalog(color), mode);
        var seen = new HashSet<string> { "T01" };
        for (var n = 0; n < 4; n++)
        {
            Assert.Equal(1, session.ChangeSelected());
            Assert.True(seen.Add(session.Composer!.Selected(CategoryGroup.Tops)!.Id), "Repeated a top before all five were shown.");
            Assert.Equal("P", session.Composer.Selected(CategoryGroup.Bottoms)!.Id);
            Assert.Equal("S", session.Composer.Selected(CategoryGroup.Footwear)!.Id);
            Assert.Null(session.Composer.Selected(CategoryGroup.Outerwear));
            Assert.Equal(mode, session.ActiveStyle);
        }
        Assert.Equal(new[] { "T01", "T02", "T03", "T04", "T05" }, seen.Order());
        var last = session.Composer!.Selected(CategoryGroup.Tops)!.Id;
        Assert.Equal(1, session.ChangeSelected());
        Assert.NotEqual(last, session.Composer.Selected(CategoryGroup.Tops)!.Id);
        Assert.Equal(mode, session.VariationStyle);
    }

    [Fact]
    public void CatalogRefreshDoesNotRestartAnUnchangedRotation()
    {
        var catalog = Catalog();
        var session = Start(catalog);
        var seen = new HashSet<string> { "T01" };
        for (var n = 0; n < 4; n++)
        {
            Assert.Equal(1, session.ChangeSelected());
            Assert.True(seen.Add(session.Composer!.Selected(CategoryGroup.Tops)!.Id));
            session.Refresh(catalog);
        }
        Assert.Equal(5, seen.Count);
    }

    [Fact]
    public void RotationCanReachLessPreferredButCompatibleStyles()
    {
        var catalog = Catalog();
        var garments = new Dictionary<string, GarmentSnapshot>(catalog.Garments);
        garments["T03"] = garments["T03"] with { StyleProfile = GarmentStyleProfile.SmartCasual };
        garments["T04"] = garments["T04"] with { Availability = Availability.Laundry };
        garments["T05"] = garments["T05"] with { StyleProfile = GarmentStyleProfile.Unknown };
        garments["SPORT"] = Item("SPORT", "Camiseta", ColorFamily.White, GarmentStyleProfile.Training);
        garments["S"] = garments["S"] with { StyleProfile = GarmentStyleProfile.SmartCasual };
        var session = Start(catalog with { Garments = garments });
        var seen = new HashSet<string> { "T01" };
        for (var n = 0; n < 2; n++)
        {
            Assert.Equal(1, session.ChangeSelected());
            Assert.True(session.StyleAssessment!.IsCompatible);
            Assert.True(seen.Add(session.Composer!.Selected(CategoryGroup.Tops)!.Id));
        }
        Assert.Equal(new[] { "T01", "T02", "T03" }, seen.Order());
        Assert.Equal("S", session.Composer!.Selected(CategoryGroup.Footwear)!.Id);
    }

    [Fact]
    public void MarkedCoatCannotHideAValidTopVariationByBeingRemovedFromTheWinningProposal()
    {
        var garments = new[]
        {
            Item("P", "Vaquero", ColorFamily.Navy), Item("T01", "Camiseta", ColorFamily.White),
            Item("T02", "Camiseta", ColorFamily.LightBlue, GarmentStyleProfile.Training),
            Item("T03", "Camiseta", ColorFamily.White), Item("S", "Zapatillas", ColorFamily.Cream),
            Item("S2", "Zapatillas", ColorFamily.Cream, GarmentStyleProfile.Training),
            Item("C1", "Chaqueta", ColorFamily.LightBlue, GarmentStyleProfile.SmartCasual)
        }.ToDictionary(i => i.Id);
        var session = Start(LocalWardrobeState.Empty with { Garments = garments }, PaletteIntent.Related);
        session.Choose(CategoryGroup.Outerwear, "C1");
        session.SelectAllChanges();
        Assert.Equal(1, session.ChangeSelected());
        Assert.Equal("T03", session.Composer!.Selected(CategoryGroup.Tops)!.Id);
        Assert.Equal("S", session.Composer.Selected(CategoryGroup.Footwear)!.Id);
        Assert.Equal("C1", session.Composer.Selected(CategoryGroup.Outerwear)!.Id);
        Assert.True(session.StyleAssessment!.IsCompatible);
    }

    [Fact]
    public void ProtectedEmptyRequiredSlotCannotCreatePhantomFreshness()
    {
        var garments = new[]
        {
            Item("P", "Vaquero", ColorFamily.Navy), Item("T01", "Camiseta", ColorFamily.White),
            Item("S", "Zapatillas", ColorFamily.Cream), Item("S2", "Zapatillas", ColorFamily.Cream),
            Item("S3", "Zapatillas", ColorFamily.Cream)
        }.ToDictionary(i => i.Id);
        var session = Start(LocalWardrobeState.Empty with { Garments = garments });
        session.Choose(CategoryGroup.Tops, null);
        session.SetChangeSelected(CategoryGroup.Footwear, true);
        for (var cycle = 0; cycle < 3; cycle++)
        {
            var seen = new HashSet<string>();
            for (var n = 0; n < 3; n++)
            {
                Assert.True(seen.Add(session.Composer!.Selected(CategoryGroup.Footwear)!.Id),
                    $"Cycle {cycle}, step {n}: {session.Composer.Selected(CategoryGroup.Footwear)!.Id}");
                Assert.Equal(1, session.ChangeSelected());
                Assert.Null(session.Composer.Selected(CategoryGroup.Tops));
            }
            Assert.Equal(new[] { "S", "S2", "S3" }, seen.Order());
        }
    }

    [Fact]
    public void ASeenPartnerCanBeReusedToReachAFreshCompatibleTop()
    {
        var catalog = Catalog();
        var garments = new Dictionary<string, GarmentSnapshot>(catalog.Garments);
        garments["T03"] = garments["T03"] with { StyleProfile = GarmentStyleProfile.SmartCasual };
        garments["T04"] = garments["T04"] with { Availability = Availability.Retired };
        garments["T05"] = garments["T05"] with { Availability = Availability.Retired };
        garments["S"] = garments["S"] with { StyleProfile = GarmentStyleProfile.SmartCasual };
        garments["S2"] = Item("S2", "Zapatillas", ColorFamily.Cream, GarmentStyleProfile.Training);
        var session = Start(catalog with { Garments = garments });
        session.SetChangeSelected(CategoryGroup.Footwear, true);
        var seen = new HashSet<string> { "T01" };
        for (var n = 0; n < 2; n++)
        {
            Assert.True(session.ChangeSelected() > 0);
            Assert.True(session.StyleAssessment!.IsCompatible);
            Assert.True(seen.Add(session.Composer!.Selected(CategoryGroup.Tops)!.Id));
        }
        Assert.Equal(new[] { "T01", "T02", "T03" }, seen.Order());
        Assert.Equal("S", session.Composer!.Selected(CategoryGroup.Footwear)!.Id);
    }

    [Fact]
    public void SeveralMarkedSlotsCanLeaveAnExhaustedSlotInPlaceWhileShowingFreshTops()
    {
        var catalog = Catalog();
        var garments = new Dictionary<string, GarmentSnapshot>(catalog.Garments)
        {
            ["S2"] = Item("S2", "Zapatillas", ColorFamily.Cream)
        };
        var session = Start(catalog with { Garments = garments });
        session.SetChangeSelected(CategoryGroup.Footwear, true);
        var seen = new HashSet<string> { "T01" };
        for (var n = 0; n < 4; n++)
        {
            Assert.True(session.ChangeSelected() > 0);
            Assert.True(seen.Add(session.Composer!.Selected(CategoryGroup.Tops)!.Id),
                $"Step {n}: top {session.Composer.Selected(CategoryGroup.Tops)!.Id}, footwear {session.Composer.Selected(CategoryGroup.Footwear)!.Id}");
            Assert.Contains(session.Composer.Selected(CategoryGroup.Footwear)!.Id, new[] { "S", "S2" });
            Assert.Equal("P", session.Composer.Selected(CategoryGroup.Bottoms)!.Id);
        }
        Assert.Equal(5, seen.Count);
    }
}
