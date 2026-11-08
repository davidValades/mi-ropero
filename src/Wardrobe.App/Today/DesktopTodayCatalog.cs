using Wardrobe.Persistence;
using Wardrobe.Domain;
using Wardrobe.Today;
using System.Security.Cryptography;
using System.Text.Json;
namespace Wardrobe.App.Today;
public sealed class DesktopTodayCatalog(WardrobeStore store, Func<Guid> profile)
{
    public Guid ReadProfileId() => profile();
    public TodayCatalogInput Read()
    {
        var id = profile();
        if (id == Guid.Empty) throw new InvalidOperationException("No hay perfil local válido.");
        // Store loads new domain objects each time; no editor/composer objects are shared.
        var garments = store.GetAll().OrderBy(i => i.Id, StringComparer.Ordinal).ToArray();
        var outfits = store.GetOutfits().OrderBy(o => o.Id, StringComparer.Ordinal)
            .Select(o => new TodaySavedOutfit(o.Id, o.ItemIds.ToArray())).ToArray();
        if (id != profile()) throw new InvalidOperationException("El perfil ha cambiado.");
        var history = store.GetWearHistory().OrderBy(h => h.Date).ThenBy(h => h.ItemId, StringComparer.Ordinal).ToArray();
        var preferences = store.GetOutfitPreferences().Where(p => !p.IsDeleted && p.Value.HasValue)
            .Select(p => new OutfitPreference(p.Key, p.ItemIds.ToArray(), p.Value!.Value) { IsSuperLike = p.IsSuperLike }).ToArray();
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new { Garments = garments, Outfits = outfits, History = history, Preferences = preferences });
        return new(id, Convert.ToHexString(SHA256.HashData(bytes)), garments, outfits) { History = history, Preferences = preferences };
    }
}
