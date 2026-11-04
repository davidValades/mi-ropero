using Wardrobe.Domain;
using System.Text.Json;
using Wardrobe.Today;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;

namespace Wardrobe.Web.Today;

public sealed record ForecastWindowResult(IReadOnlyList<ForecastSnapshot> Days, bool IsSaved, string? Notice);
public sealed record ForecastOutfitDay(DateOnly Day, ForecastSnapshot? Forecast, TodayClimateContext Climate,
    TodayOutfitProposal? Proposal, int AlternativeCount, bool IsPartial)
{
    public bool IsWorn { get; init; }
}

/// <summary>Read-only suggestions. Neither the weather cache nor simulated laundry edits the wardrobe.</summary>
public sealed class FourDayOutfitService(IForecastWindowClient client, IWeatherBrowser browser, TimeProvider clock)
{
    private sealed record CacheKey(Guid Device, long Generation, WeatherSelection Selection);
    private CacheKey? _key;
    private IReadOnlyList<ForecastSnapshot> _cached = [];

    public async Task<ForecastWindowResult> LoadForecastAsync(TodayWeatherRecord record, DateOnly today, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (record.DeviceId is not { } device || record.Selection.Mode == WeatherLocationMode.None ||
            record.Selection.Area is not { Cell.IsValid: true } area)
            return new([], false, "Elige tu zona en Inicio para adaptar las propuestas al tiempo.");
        var key = new CacheKey(device, record.Generation, record.Selection);
        var now = clock.GetUtcNow();
        bool Fresh(ForecastSnapshot f, TimeSpan age) => f.Area.Cell == area.Cell && f.Day >= today && f.Day <= today.AddDays(3) &&
            now >= f.DownloadedAtUtc && now - f.DownloadedAtUtc < age;
        var saved = _key == key ? _cached.Where(f => Fresh(f, TimeSpan.FromHours(24))).ToArray() : [];
        var online = await browser.IsOnlineAsync(ct);
        if (online && saved.Length == 4 && saved.All(f => Fresh(f, TimeSpan.FromMinutes(30)))) return new(saved, false, null);
        if (online)
        {
            try
            {
                var fetched = await client.GetFourDayForecastAsync(area, ct);
                ct.ThrowIfCancellationRequested();
                now = clock.GetUtcNow();
                if (fetched.Count != 4 || fetched.Any(f => !Fresh(f, TimeSpan.FromMinutes(30))) ||
                    !fetched.Select(f => f.Day).SequenceEqual(Enumerable.Range(0, 4).Select(today.AddDays)))
                    throw new InvalidDataException("La previsión no corresponde a estos cuatro días.");
                _key = key; _cached = fetched.ToArray();
                return new(_cached, false, null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or InvalidOperationException or System.Text.Json.JsonException or OperationCanceledException)
            { /* The last valid forecast remains useful when a download fails. */ }
        }
        if (saved.Length > 0) return new(saved, true, "Última previsión descargada.");
        var daily = record.Forecast is { } previous && Fresh(previous, TimeSpan.FromHours(24)) ? new[] { previous } : [];
        return new(daily, true, "No se pudo actualizar la previsión. Los días sin datos se muestran sin ajuste meteorológico.");
    }

    public async Task<IReadOnlyList<ForecastOutfitDay>> GenerateAsync(LocalWardrobeState catalog, DateOnly today,
        ForecastWindowResult window, OutfitOccasion occasion, IReadOnlyDictionary<DateOnly, int>? rotations, CancellationToken ct,
        TodayOutfitProposal? recordedToday = null)
    {
        ct.ThrowIfCancellationRequested();
        var now = clock.GetUtcNow();
        recordedToday = RecoverRecordedToday(catalog, today, recordedToday);
        var garments = WebCatalogMapper.ToDomain(catalog.Garments.Values, catalog.Brands).ToArray();
        var context = WebCatalogMapper.ToRecommendationContext(catalog, today, now);
        var history = context.History.ToList();
        var hypotheticalLaundry = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        var previousCores = new HashSet<string>(StringComparer.Ordinal);
        var priorPieces = new List<string>();
        var result = new List<ForecastOutfitDay>(4);
        var engine = new Wardrobe.Today.TodayOutfitService(maxVisitedNodes: 12000);
        foreach (var day in Enumerable.Range(0, 4).Select(today.AddDays))
        {
            ct.ThrowIfCancellationRequested();
            var forecast = window.Days.FirstOrDefault(f => f.Day == day);
            var climate = forecast is null ? TodayClimateContext.Empty : ClimateFor(forecast, day, now, window.IsSaved);
            var at = day == today ? now : Noon(day, forecast?.TimeZone);
            var eligible = garments.Where(g => !hypotheticalLaundry.TryGetValue(g.Id, out var until) || at >= until).ToArray();
            var input = new TodayCatalogInput(catalog.DeviceId ?? Guid.Empty, "four-day-preview", eligible,
                catalog.Outfits.Values.Where(o => !o.IsDeleted).Select(o => new TodaySavedOutfit(o.Id, o.ItemIds)).ToArray())
                { History = history.ToArray(), Preferences = context.Preferences };
            var batch = day == today && recordedToday is not null
                ? new TodayOutfitBatch([recordedToday], false)
                : await engine.GenerateBatchAsync(input, climate, day, occasion, at, ct);
            string Core(TodayOutfitProposal p) => OutfitPreferenceKey.Create(p.ItemIds.Where(id =>
                catalog.Garments.TryGetValue(id, out var g) && OutfitSlots.Resolve(g.Category) != OutfitSlot.Outerwear).ToArray());
            var candidates = batch.Proposals.Where(p => !previousCores.Contains(Core(p)))
                .OrderBy(p => p.ItemIds.Sum(id => priorPieces.Count(old => old == id))).ToArray();
            var index = rotations?.GetValueOrDefault(day) ?? 0;
            var selected = candidates.Length == 0 ? null : candidates[(int)((uint)index % (uint)candidates.Length)];
            result.Add(new(day, forecast, climate, selected, candidates.Length, batch.IsPartial) { IsWorn = day == today && recordedToday is not null });
            if (selected is null) continue;
            previousCores.Add(Core(selected)); priorPieces.AddRange(selected.ItemIds);
            foreach (var id in selected.ItemIds)
            {
                history.Add(new(id, day));
                if (AutomaticLaundryPolicy.RequiresTimedLaundryHold(catalog.Garments[id].Category)) hypotheticalLaundry[id] = at.AddHours(96);
            }
            // Give the browser a rendering/cancellation opportunity between searches.
            await Task.Delay(1, ct);
        }
        return result.AsReadOnly();
    }

    private static TodayOutfitProposal? RecoverRecordedToday(LocalWardrobeState catalog, DateOnly day, TodayOutfitProposal? preferred)
    {
        var active = catalog.WearHistory.Where(w => !w.IsDeleted && w.Date == day).Select(w => w.ItemId).ToHashSet(StringComparer.Ordinal);
        if (preferred is not null && preferred.ItemIds.All(id => active.Contains(id) && catalog.Garments.GetValueOrDefault(id) is { IsDeleted: false }))
            return preferred with { Reason = "Ya te lo has puesto hoy" };
        foreach (var look in catalog.WearLooks.Reverse().Where(l => !l.IsDeleted && l.Date == day &&
            catalog.WearLookProjections.GetValueOrDefault(l.Id)?.Hidden != true))
        {
            if (look.ItemIds.Count == 0 || look.ItemIds.Any(id => !active.Contains(id) || catalog.Garments.GetValueOrDefault(id) is not { IsDeleted: false })) continue;
            var pieces = WebCatalogMapper.ToDomain(look.ItemIds.Select(id => catalog.Garments[id])).ToArray();
            var anchor = pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) is OutfitSlot.Base or OutfitSlot.MidLayer)
                ?? pieces.FirstOrDefault(i => OutfitSlots.Resolve(i.Category) != OutfitSlot.Unknown);
            if (anchor is null) continue;
            var ids = look.ItemIds.Order(StringComparer.Ordinal).ToArray();
            return new(JsonSerializer.Serialize(ids), anchor.Id, ids, OutfitStyleRules.DefaultOccasion(anchor.StyleProfile),
                "Ya te lo has puesto hoy", false, look.SourceOutfitId) { LastWorn = day };
        }
        return null;
    }

    public static TodayClimateContext ClimateFor(ForecastSnapshot forecast, DateOnly day, DateTimeOffset now, bool saved)
    {
        if (forecast.Day != day || now < forecast.DownloadedAtUtc || now - forecast.DownloadedAtUtc >= TimeSpan.FromHours(24) ||
            Wardrobe.Today.DailyWeatherSummary.GetZone(forecast.TimeZone) is not { } zone)
            return TodayClimateContext.Empty;
        var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        if (day < localToday || day > localToday.AddDays(3)) return TodayClimateContext.Empty;
        if (day == localToday) return Wardrobe.Today.TodayWeatherRules.BuildContext(forecast, saved, now);
        var hourly = Wardrobe.Today.WeatherForecastValidation.ValidatedHourly(forecast) ?? [];
        var points = hourly.Select(p => new { Hour = TimeZoneInfo.ConvertTime(p.InstantUtc, zone).Hour, Temperature = p.ApparentC ?? p.TemperatureC }).ToArray();
        var temperatures = points.Where(p => p.Hour is >= 6 and < 20 && p.Temperature.HasValue)
            .Select(p => p.Temperature!.Value).Order().ToArray();
        var representative = temperatures.Length == 0
            ? forecast.MinC is { } min && forecast.MaxC is { } max && min <= max ? (min + max) / 2 : (double?)null
            : (temperatures[(temperatures.Length - 1) / 2] + temperatures[temperatures.Length / 2]) / 2;
        var band = Wardrobe.Today.TodayWeatherRules.Classify(null, representative);
        return new(band, saved, forecast.RainProbability >= 60, forecast.DailyWindMaxKmh >= 35,
            band is ThermalBand.Mild or ThermalBand.Hot && points.Any(p => p.Hour >= 20 && p.Temperature < 14))
            { IsApproximate = temperatures.Length == 0 && band != ThermalBand.None };
    }

    private static DateTimeOffset Noon(DateOnly day, string? timeZone)
    {
        var local = day.ToDateTime(new TimeOnly(12, 0));
        var zone = timeZone is null ? TimeZoneInfo.Local : Wardrobe.Today.DailyWeatherSummary.GetZone(timeZone) ?? TimeZoneInfo.Local;
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone), TimeSpan.Zero);
    }
}
