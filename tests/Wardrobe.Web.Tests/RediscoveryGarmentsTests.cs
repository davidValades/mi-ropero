using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.State;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class RediscoveryGarmentsTests
{
    [Fact]
    public void RediscoveryReturnsAutomaticallyCleanGarmentAtExactDeadlineWithoutPersisting()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe(); var garments = catalog.Garments.ToDictionary();
        var availableAt = new DateTimeOffset(2026, 10, 16, 12, 0, 0, TimeSpan.Zero); var id = Guid.NewGuid();
        garments["W001"] = garments["W001"] with { Availability = Availability.Laundry, Laundry = new(id, id, availableAt.AddHours(-96), availableAt) };
        garments["W002"] = garments["W002"] with { Availability = Availability.Repair };
        garments["W003"] = garments["W003"] with { Availability = Availability.Repair };
        catalog = catalog with { Garments = garments };
        Assert.Empty(RediscoveryGarments.Select(catalog, availableAt.AddTicks(-1)));
        Assert.Equal("W001", Assert.Single(RediscoveryGarments.Select(catalog, availableAt)).ItemId);
        Assert.Equal(Availability.Laundry, catalog.Garments["W001"].Availability);
        Assert.Empty(catalog.Outbox);
    }

    [Fact]
    public void RediscoveryPrioritizesNeverWornThenLeastUsedThenOldest()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe();
        var day = new DateOnly(2026, 10, 16);
        catalog = catalog with { WearHistory = [new("W001", day, false, 1), new("W003", day.AddDays(-10), false, 1)] };
        var before = JsonSerializer.Serialize(catalog);
        var suggestions = RediscoveryGarments.Select(catalog, DateTimeOffset.UtcNow);
        Assert.Equal(new[] { "W002", "W003", "W001" }, suggestions.Select(s => s.ItemId));
        Assert.Equal(new[] { 0, 1, 1 }, suggestions.Select(s => s.Stats.Count));
        Assert.Equal(before, JsonSerializer.Serialize(catalog));
        Assert.Empty(catalog.Outbox); Assert.Empty(catalog.Outfits);
    }

    [Fact]
    public void RediscoveryOmitsUnavailableDeletedAccessoriesAndIgnoresDeletedWear()
    {
        var catalog = WebFixtures.OutfitReadyWardrobe(); var items = catalog.Garments.ToDictionary(); var source = items["W001"];
        items["washed"] = source with { Id = "washed", Availability = Availability.Laundry };
        items["retired"] = source with { Id = "retired", Availability = Availability.Retired };
        items["deleted"] = source with { Id = "deleted", IsDeleted = true };
        items["accessory"] = source with { Id = "accessory", Category = "Cinturón" };
        catalog = catalog with { Garments = items, WearHistory = [new("W001", new(2026, 10, 16), true, 1)] };
        var suggestions = RediscoveryGarments.Select(catalog, DateTimeOffset.UtcNow);
        Assert.Equal(new[] { "W001", "W002", "W003" }, suggestions.Select(s => s.ItemId));
        Assert.All(suggestions, s => Assert.Equal(0, s.Stats.Count));
    }
}
