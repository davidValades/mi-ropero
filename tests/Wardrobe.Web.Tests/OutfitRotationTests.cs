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
        session.Choose(OutfitSlot.Base, "T01");
        session.SelectVariationStyle(mode);
        session.SetChangeSelected(OutfitSlot.Base, true);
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
            Assert.True(seen.Add(session.Composer!.Selected(OutfitSlot.Base)!.Id), "Repeated a top before all five were shown.");
            Assert.Equal("P", session.Composer.Selected(OutfitSlot.Bottoms)!.Id);
            Assert.Equal("S", session.Composer.Selected(OutfitSlot.Footwear)!.Id);
            Assert.Null(session.Composer.Selected(OutfitSlot.Outerwear));
            Assert.Equal(mode, session.ActiveStyle);
        }
        Assert.Equal(new[] { "T01", "T02", "T03", "T04", "T05" }, seen.Order());
        var last = session.Composer!.Selected(OutfitSlot.Base)!.Id;
        Assert.Equal(0, session.ChangeSelected());
        session.RestartRecommendationAlternatives();
        Assert.Equal(1, session.ChangeSelected());
        Assert.NotEqual(last, session.Composer.Selected(OutfitSlot.Base)!.Id);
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
            Assert.True(seen.Add(session.Composer!.Selected(OutfitSlot.Base)!.Id));
            session.Refresh(catalog);
        }
        Assert.Equal(5, seen.Count);
    }

    [Theory]
    [InlineData(PaletteIntent.Balanced, ColorFamily.White)]
    [InlineData(PaletteIntent.Related, ColorFamily.LightBlue)]
    [InlineData(PaletteIntent.Accent, ColorFamily.Mustard)]
    public void ChangingSelectedKeepsProtectedSlotsAndModeWithTimedLaundry(PaletteIntent mode, ColorFamily color)
    {
        var clock = new TodayClock();
        var catalog = Catalog(color);
        var garments = catalog.Garments.ToDictionary(p => p.Key, p => p.Value);
        var source = Guid.NewGuid();
        garments["T02"] = garments["T02"] with { Availability = Availability.Laundry,
            Laundry = new(source, source, clock.Now, clock.Now.AddHours(96)) };
        catalog = catalog with { Garments = garments };
        var session = OutfitEditorSession.Create(catalog, "P", clock);
        session.Choose(OutfitSlot.Base, "T01");
        session.SelectVariationStyle(mode);
        session.SetChangeSelected(OutfitSlot.Base, true);
        for (var n = 0; n < 3; n++)
        {
            Assert.Equal(1, session.ChangeSelected());
            Assert.NotEqual("T02", session.Composer!.Selected(OutfitSlot.Base)!.Id);
            Assert.Equal("P", session.Composer.Selected(OutfitSlot.Bottoms)!.Id);
            Assert.Equal("S", session.Composer.Selected(OutfitSlot.Footwear)!.Id);
            Assert.Null(session.Composer.Selected(OutfitSlot.Outerwear));
            Assert.Equal(mode, session.ActiveStyle);
        }
        clock.Now = clock.Now.AddHours(96);
        session.Refresh(catalog);
        Assert.Contains(session.Composer!.EligibleCandidates(OutfitSlot.Base), i => i.Id == "T02");
        Assert.Equal(Availability.Laundry, catalog.Garments["T02"].Availability);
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
            Assert.True(seen.Add(session.Composer!.Selected(OutfitSlot.Base)!.Id));
        }
        Assert.Equal(new[] { "T01", "T02", "T03" }, seen.Order());
        Assert.Equal("S", session.Composer!.Selected(OutfitSlot.Footwear)!.Id);
    }

    [Fact]
    public void MarkedCoatCannotHideAValidTopVariationByBeingRemovedFromTheWinningProposal()
    {
        var garments = new[]
        {
            Item("P", "Vaquero", ColorFamily.Navy), Item("T01", "Camiseta", ColorFamily.White),
            Item("T02", "Camiseta", ColorFamily.LightBlue, GarmentStyleProfile.Training),
            Item("T03", "Camiseta", ColorFamily.LightBlue), Item("S", "Zapatillas", ColorFamily.Cream),
            Item("S2", "Zapatillas", ColorFamily.Cream, GarmentStyleProfile.Training),
            Item("C1", "Chaqueta", ColorFamily.LightBlue, GarmentStyleProfile.SmartCasual)
        }.ToDictionary(i => i.Id);
        var session = Start(LocalWardrobeState.Empty with { Garments = garments }, PaletteIntent.Related);
        session.Choose(OutfitSlot.Outerwear, "C1");
        session.SelectAllChanges();
        Assert.Equal(new[] { "C1", "P", "S", "T01" }, session.IntendedIds.Order());
        var changed = session.ChangeSelected();
        Assert.Equal(new[] { "C1", "P", "S", "T03" }, session.IntendedIds.Order());
        Assert.Equal(1, changed);
        Assert.Equal("T03", session.Composer!.Selected(OutfitSlot.Base)!.Id);
        Assert.Equal("S", session.Composer.Selected(OutfitSlot.Footwear)!.Id);
        Assert.Equal("C1", session.Composer.Selected(OutfitSlot.Outerwear)!.Id);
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
        session.Choose(OutfitSlot.Base, null);
        session.SetChangeSelected(OutfitSlot.Footwear, true);
        for (var cycle = 0; cycle < 3; cycle++)
        {
            var seen = new HashSet<string>();
            for (var n = 0; n < 3; n++)
            {
                Assert.True(seen.Add(session.Composer!.Selected(OutfitSlot.Footwear)!.Id),
                    $"Cycle {cycle}, step {n}: {session.Composer.Selected(OutfitSlot.Footwear)!.Id}");
                if (n < 2) Assert.Equal(1, session.ChangeSelected());
                else Assert.Equal(0, session.ChangeSelected());
                Assert.Null(session.Composer.Selected(OutfitSlot.Base));
            }
            Assert.Equal(new[] { "S", "S2", "S3" }, seen.Order());
            session.RestartRecommendationAlternatives();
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
        session.SetChangeSelected(OutfitSlot.Footwear, true);
        var seen = new HashSet<string> { "T01" };
        var signatures = new HashSet<string> { OutfitPreferenceKey.Create(session.IntendedIds) };
        for (var n = 0; n < 4; n++)
        {
            Assert.True(session.ChangeSelected() > 0);
            Assert.True(session.StyleAssessment!.IsCompatible);
            Assert.True(signatures.Add(OutfitPreferenceKey.Create(session.IntendedIds)));
            seen.Add(session.Composer!.Selected(OutfitSlot.Base)!.Id);
            if (session.Composer.Selected(OutfitSlot.Base)!.Id == "T03")
                Assert.Equal("S", session.Composer.Selected(OutfitSlot.Footwear)!.Id);
        }
        Assert.Equal(new[] { "T01", "T02", "T03" }, seen.Order());
        Assert.Equal(5, signatures.Count);
        Assert.Equal(0, session.ChangeSelected());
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
        session.SetChangeSelected(OutfitSlot.Footwear, true);
        var seen = new HashSet<string> { "T01" };
        var signatures = new HashSet<string> { OutfitPreferenceKey.Create(session.IntendedIds) };
        for (var n = 0; n < 9; n++)
        {
            Assert.True(session.ChangeSelected() > 0);
            Assert.True(signatures.Add(OutfitPreferenceKey.Create(session.IntendedIds)));
            seen.Add(session.Composer!.Selected(OutfitSlot.Base)!.Id);
            Assert.Contains(session.Composer.Selected(OutfitSlot.Footwear)!.Id, new[] { "S", "S2" });
            Assert.Equal("P", session.Composer.Selected(OutfitSlot.Bottoms)!.Id);
        }
        Assert.Equal(5, seen.Count);
        Assert.Equal(10, signatures.Count);
        Assert.Equal(0, session.ChangeSelected());
    }
}
