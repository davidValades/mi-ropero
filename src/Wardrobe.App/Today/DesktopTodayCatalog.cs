using Wardrobe.Persistence;
using Wardrobe.Domain;
using Wardrobe.Today;
using System.Security.Cryptography;
using System.Text.Json;
namespace Wardrobe.App.Today;
public sealed class DesktopTodayCatalog(WardrobeStore store, Func<Guid> profile, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    public Guid ReadProfileId() => profile();
    public TodayCatalogInput Read()
    {
        var id = profile();
        if (id == Guid.Empty) throw new InvalidOperationException("No hay perfil local válido.");
        // Store loads new domain objects each time; no editor/composer objects are shared.
        var garments = store.GetAll().OrderBy(i => i.Id, StringComparer.Ordinal).ToArray();
        var outfits = store.GetOutfits().OrderBy(o => o.Id, StringComparer.Ordinal)
            .Select(o => new TodaySavedOutfit(o.Id, o.ItemIds.ToArray())).ToArray();
        var now = _clock.GetUtcNow();
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, _clock.LocalTimeZone).DateTime);
        var context = ReadRecommendationContext(store, garments, day, now);
        if (id != profile()) throw new InvalidOperationException("El perfil ha cambiado.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Garments = garments, Outfits = outfits, context.History, context.Preferences, context.WornLooks });
        return new(id, Convert.ToHexString(SHA256.HashData(bytes)), garments, outfits)
            { History = context.History, Preferences = context.Preferences, WornLooks = context.WornLooks, LearningWardrobe = context.LearningWardrobe };
    }

    public static RecommendationContext ReadRecommendationContext(WardrobeStore store, IReadOnlyCollection<ClothingItem> garments,
        DateOnly day, DateTimeOffset now)
    {
        var history = store.GetWearHistory().OrderBy(h => h.Date).ThenBy(h => h.ItemId, StringComparer.Ordinal).ToArray();
        var preferences = store.GetOutfitPreferences().Where(p => !p.IsDeleted && p.Value.HasValue)
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new OutfitPreference(p.Key, p.ItemIds.ToArray(), p.Value!.Value) { IsSuperLike = p.IsSuperLike }).ToArray();
        var knownIds = garments.Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        var wornLooks = store.GetRecommendationWearLooks(day)
            .Where(look => !look.IsDeleted && look.Id != Guid.Empty && look.Date != default && look.Date <= day &&
                look.ItemIds.Count is >= 2 and <= 100 && !look.ItemIds.Any(string.IsNullOrWhiteSpace) &&
                look.ItemIds.Distinct(StringComparer.Ordinal).Count() == look.ItemIds.Count && look.ItemIds.All(knownIds.Contains))
            .OrderBy(look => look.Date).ThenBy(look => look.Id)
            .Select(look => new WearLookEntry(look.Id, look.Date, look.ItemIds, look.SourceOutfitId, look.SourceOutfitName)).ToArray();
        return new(day, now, history, preferences) { WornLooks = Array.AsReadOnly(wornLooks), LearningWardrobe = garments };
    }
}
