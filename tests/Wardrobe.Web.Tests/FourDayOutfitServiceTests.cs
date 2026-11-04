using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Today;
using Wardrobe.Today.Models;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class FourDayOutfitServiceTests
{
    private static readonly DateOnly Day = new(2026, 11, 4);
    private static readonly DateTimeOffset Now = new(2026, 11, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly WeatherArea Area = new(new(40.4, -3.7), "Madrid");

    [Fact]
    public async Task FourDaysAreSuggestionsWithoutChangingOutfitsWearLaundryOrOutbox()
    {
        var local = Catalog();
        var before = JsonSerializer.Serialize(local);
        var result = await Service().GenerateAsync(local, Day, Window(), OutfitOccasion.Daily, null, default);
        Assert.Equal(Enumerable.Range(0, 4).Select(Day.AddDays), result.Select(d => d.Day));
        Assert.All(result, d => Assert.NotNull(d.Proposal));
        Assert.Equal(before, JsonSerializer.Serialize(local));
        Assert.Empty(local.Outbox);
        Assert.Empty(local.WearHistory);
        Assert.Empty(local.Outfits);
    }

    [Fact]
    public async Task SuggestedShirtsAreNotReusedDuringSimulatedFourDayLaundry()
    {
        var local = Catalog();
        var result = await Service().GenerateAsync(local, Day, Window(), OutfitOccasion.Daily, null, default);
        var tops = result.Select(d => Assert.Single(d.Proposal!.ItemIds, id => local.Garments[id].Category == "Camiseta")).ToArray();
        Assert.Equal(4, tops.Distinct().Count());
        Assert.All(result, d => Assert.Contains("W003", d.Proposal!.ItemIds));
        Assert.All(local.Garments.Values, g => Assert.Equal(Availability.Available, g.Availability));
    }

    [Fact]
    public async Task RealLaundryBecomesEligibleOnlyAfterItsActualReleaseInstant()
    {
        var local = Catalog();
        var id = Guid.NewGuid();
        var started = Now.AddHours(-60);
        var hold = new LaundryHold(id, id, started, started.AddHours(96));
        local = local with { Garments = local.Garments.ToDictionary(p => p.Key, p =>
            p.Value.Category == "Camiseta" ? p.Value with { Availability = Availability.Laundry, Laundry = hold } : p.Value) };
        var days = await Service().GenerateAsync(local, Day, Window(), OutfitOccasion.Daily, null, default);
        Assert.Null(days[0].Proposal);
        Assert.Null(days[1].Proposal);
        Assert.NotNull(days[2].Proposal);
        Assert.NotNull(days[3].Proposal);
    }

    [Fact]
    public async Task MissingFutureForecastIsNotReplacedWithTodaysTemperature()
    {
        var result = await Service().GenerateAsync(Catalog(), Day, new([Window().Days[0]], false, null), OutfitOccasion.Daily, null, default);
        Assert.NotNull(result[0].Forecast);
        Assert.All(result.Skip(1), d => { Assert.Null(d.Forecast); Assert.Equal(ThermalBand.None, d.Climate.Band); });
    }

    [Fact]
    public void FutureClimateUsesItsWholeDayWithoutChangingDownloadTime()
    {
        var future = Window().Days[1] with { MinC = 5, MaxC = 11 };
        var context = FourDayOutfitService.ClimateFor(future, Day.AddDays(1), Now, false);
        Assert.Equal(ThermalBand.Cold, context.Band);
        Assert.Equal(Now, future.DownloadedAtUtc);
        Assert.Equal(ThermalBand.None, FourDayOutfitService.ClimateFor(future with { DownloadedAtUtc = Now.AddHours(-24) }, future.Day, Now, true).Band);
    }

    [Fact]
    public async Task SmallWardrobeDoesNotPretendAnIdenticalOutfitIsANewSuggestion()
    {
        var local = Catalog();
        local = local with { Garments = local.Garments.Where(p => p.Key is "T0" or "W002" or "W003").ToDictionary() };
        var result = await Service().GenerateAsync(local, Day, Window(), OutfitOccasion.Daily, null, default);
        Assert.NotNull(result[0].Proposal);
        Assert.All(result.Skip(1), d => Assert.Null(d.Proposal));
    }

    [Fact]
    public async Task ChangingOneDayRetainsEarlierChoicesAndDoesNotWriteAnything()
    {
        var local = Catalog();
        var service = Service();
        var first = await service.GenerateAsync(local, Day, Window(), OutfitOccasion.Daily, null, default);
        var second = await service.GenerateAsync(local, Day, Window(), OutfitOccasion.Daily,
            new Dictionary<DateOnly, int> { [Day.AddDays(1)] = 1 }, default);
        Assert.Equal(first[0].Proposal!.Key, second[0].Proposal!.Key);
        Assert.NotEqual(first[1].Proposal!.Key, second[1].Proposal!.Key);
        Assert.Empty(local.Outbox);
    }

    [Fact]
    public async Task CancelledSearchDoesNotReturnPartiallyPublishedDays()
    {
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Service().GenerateAsync(Catalog(), Day, Window(), OutfitOccasion.Daily, null, cts.Token));
    }

    [Fact]
    public async Task RecordingTodayDoesNotSimulateAnotherUnusedOutfitBeforeTomorrow()
    {
        var catalog = Catalog(); var service = Service();
        var first = await service.GenerateAsync(catalog, Day, Window(), OutfitOccasion.Daily, null, default);
        var worn = first[0].Proposal!; var operation = Guid.NewGuid();
        var garments = catalog.Garments.ToDictionary(p => p.Key, p => worn.ItemIds.Contains(p.Key) &&
            AutomaticLaundryPolicy.RequiresTimedLaundryHold(p.Value.Category)
                ? p.Value with { Availability = Availability.Laundry, Laundry = new(operation, operation, Now, Now.AddHours(96)) } : p.Value);
        var used = catalog with { Garments = garments, WearHistory = worn.ItemIds.Select(id => new WearSnapshot(id, Day, false, 1)).ToArray() };
        var after = await service.GenerateAsync(used, Day, Window(), OutfitOccasion.Daily, null, default, worn);
        Assert.Equal(worn.Key, after[0].Proposal!.Key);
        Assert.Equal(first.Skip(1).Select(d => d.Proposal!.Key), after.Skip(1).Select(d => d.Proposal!.Key));
    }

    [Fact]
    public async Task RemountRecoversActualWearAndKeepsWeatherFromTheCurrentZone()
    {
        var catalog = Catalog(); var service = Service();
        var first = await service.GenerateAsync(catalog, Day, Window(), OutfitOccasion.Daily, null, default);
        var worn = first[0].Proposal!;
        var recorded = catalog with
        {
            WearHistory = worn.ItemIds.Select(id => new WearSnapshot(id, Day, false, 1)).ToArray(),
            WearLooks = [new(Guid.NewGuid(), Day, worn.ItemIds, null, null, 1, false)]
        };
        var elsewhere = Window() with { Days = Window().Days.Select(f => f with { Area = new(new(41.4, 2.2), "Barcelona"), MinC = 4, MaxC = 10 }).ToArray() };
        var after = await Service().GenerateAsync(recorded, Day, elsewhere, OutfitOccasion.Daily, null, default);
        Assert.Equal(worn.Key, after[0].Proposal!.Key);
        Assert.True(after[0].IsWorn);
        Assert.Equal("Barcelona", after[0].Forecast!.Area.Label);
        Assert.Equal(ThermalBand.Cold, after[0].Climate.Band);
        var withoutWeather = await Service().GenerateAsync(recorded, Day, new([], false, null), OutfitOccasion.Daily, null, default);
        Assert.Null(withoutWeather[0].Forecast);
        Assert.Equal(ThermalBand.None, withoutWeather[0].Climate.Band);
        Assert.Equal(worn.Key, withoutWeather[0].Proposal!.Key);
    }

    [Fact]
    public void FuturePreviewUsesItsOwnLaundryAvailabilityWithoutEditingTheGarment()
    {
        var catalog = Catalog(); var operation = Guid.NewGuid();
        var garments = catalog.Garments.ToDictionary();
        garments["T0"] = garments["T0"] with { Availability = Availability.Laundry, Laundry = new(operation, operation, Now.AddHours(-60), Now.AddHours(36)) };
        catalog = catalog with { Garments = garments };
        var today = Wardrobe.Web.State.OutfitEditorSession.FromProposal(catalog, "T0", ["T0", "W002", "W003"], OutfitOccasion.Daily, new FixedClock());
        var future = Wardrobe.Web.State.OutfitEditorSession.FromProposal(catalog, "T0", ["T0", "W002", "W003"], OutfitOccasion.Daily,
            new ForecastPreviewClock(Day.AddDays(2), "Europe/Madrid"));
        Assert.NotEmpty(today.Issues);
        Assert.Empty(future.Issues);
        Assert.Equal("T0", future.Composer!.Selected(OutfitSlot.Base)!.Id);
        Assert.Equal(Availability.Laundry, catalog.Garments["T0"].Availability);
    }

    [Fact]
    public async Task PartialActualWearDoesNotReserveAnAdditionalUnwornShirt()
    {
        var catalog = Catalog(); var operation = Guid.NewGuid();
        var garments = catalog.Garments.ToDictionary();
        garments["T0"] = garments["T0"] with { Availability = Availability.Laundry, Laundry = new(operation, operation, Now, Now.AddHours(96)) };
        catalog = catalog with { Garments = garments, WearHistory = [new("T0", Day, false, 1), new("W002", Day, false, 1)],
            WearLooks = [new(Guid.NewGuid(), Day, ["T0", "W002"], null, null, 1, false)] };
        var days = await Service().GenerateAsync(catalog, Day, Window(), OutfitOccasion.Daily, null, default);
        Assert.True(days[0].IsWorn);
        Assert.Equal(new[] { "T0", "W002" }, days[0].Proposal!.ItemIds);
        Assert.Contains("T1", days[1].Proposal!.ItemIds);
    }

    internal static LocalWardrobeState Catalog()
    {
        var local = WebFixtures.OutfitReadyWardrobe();
        var garments = local.Garments.Where(p => p.Key != "W001").ToDictionary();
        garments["W002"] = garments["W002"] with { PrimaryColor = ColorFamily.Navy };
        for (var i = 0; i < 7; i++) garments[$"T{i}"] = local.Garments["W001"] with
        { Id = $"T{i}", Category = "Camiseta", Model = "Camiseta " + i, PrimaryColor = ColorFamily.White, SleeveLength = SleeveLength.Short };
        return local with { Garments = garments };
    }

    private static ForecastWindowResult Window() => new(Enumerable.Range(0, 4)
        .Select(i => new ForecastSnapshot(Area, Day.AddDays(i), "Europe/Madrid", Now, null, null, 19, 25, null, null, 10)
        { DailyWeatherCode = 1, DailyWindMaxKmh = 8 }).ToArray(), false, null);

    private static FourDayOutfitService Service() => new(new UnusedClient(), new TodayBrowser { Day = Day }, new FixedClock());
    private sealed class UnusedClient : IForecastWindowClient
    {
        public Task<IReadOnlyList<ForecastSnapshot>> GetFourDayForecastAsync(WeatherArea area, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
}
