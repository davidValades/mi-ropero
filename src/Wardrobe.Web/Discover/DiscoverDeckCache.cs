using System.Security.Cryptography;
using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.Discover;

internal sealed record DiscoverDeckKey(Guid? DeviceId, DateOnly Day, OutfitOccasion Occasion, bool Reviewing, string CatalogHash)
{
    public static DiscoverDeckKey Create(LocalWardrobeState catalog, OutfitOccasion occasion, bool reviewing)
    {
        var input = JsonSerializer.SerializeToUtf8Bytes(new
        {
            catalog.Garments,
            catalog.Brands,
            catalog.Outfits,
            catalog.OutfitPreferences,
            catalog.WearLooks,
            catalog.WearLookProjections,
            catalog.WearHistory,
            catalog.WearSources,
            catalog.WearVersions
        });
        return new(catalog.DeviceId, DateOnly.FromDateTime(DateTime.Now), occasion, reviewing,
            Convert.ToHexString(SHA256.HashData(input)));
    }
}

public sealed class DiscoverDeckCache
{
    private DiscoverDeckKey? _key;
    private DiscoverDeckBatch? _batch;

    internal DiscoverDeckBatch? Find(DiscoverDeckKey key) => _key == key ? _batch : null;

    internal void Store(DiscoverDeckKey key, DiscoverDeckBatch batch)
    {
        _key = key;
        _batch = batch;
    }

    public void Clear()
    {
        _key = null;
        _batch = null;
    }
}
