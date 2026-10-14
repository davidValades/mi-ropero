using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Contracts;
using Wardrobe.Domain.Brands;

namespace Wardrobe.Web.Offline;

public sealed partial record LocalWardrobeState
{
    public IReadOnlyDictionary<Guid, BrandSnapshot> Brands { get; init; } = new Dictionary<Guid, BrandSnapshot>();
    public long BrandCatalogRevision { get; init; }
    public bool BrandCatalogInitialized { get; init; }

    public LocalWardrobeState WithBrandCatalog(BrandCatalogSnapshot catalog)
    {
        if (catalog.Revision < 0) throw new InvalidDataException("La revisión de marcas no es válida.");
        var brands = new Dictionary<Guid, BrandSnapshot>(Brands ?? new Dictionary<Guid, BrandSnapshot>());
        foreach (var brand in catalog.Brands) MergeBrand(brands, brand);
        return this with { Brands = brands, BrandCatalogInitialized = true,
            BrandCatalogRevision = Math.Max(BrandCatalogRevision, catalog.Revision) };
    }

    private LocalWardrobeState ProjectBrands(LocalWardrobeState original, IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull)
    {
        var brands = new Dictionary<Guid, BrandSnapshot>(original.Brands ?? new Dictionary<Guid, BrandSnapshot>());
        foreach (var change in pull.Changes.Where(c => c.EntityKind == SyncEntityKind.Brand).OrderBy(c => c.ServerRevision))
        {
            var brand = JsonSerializer.Deserialize<BrandSnapshot>(change.PayloadJson, Json) ?? throw new InvalidDataException("Falta la marca sincronizada.");
            if (change.EntityId != brand.Id.ToString("D")) throw new InvalidDataException("La marca no coincide con su referencia.");
            MergeBrand(brands, brand with { Version = change.EntityVersion });
        }
        var resolutions = new Dictionary<Guid, BrandSelectionSnapshot>();
        foreach (var receipt in receipts.Where(r => r.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied && r.BrandResolution is not null))
        {
            var op = original.Outbox.FirstOrDefault(o => o.OperationId == receipt.OperationId && o.EntityKind == SyncEntityKind.Brand);
            if (op is null || !Guid.TryParse(op.EntityId, out var alias) || receipt.BrandResolution?.BrandId is not { } canonical) continue;
            resolutions[alias] = receipt.BrandResolution;
            if (!brands.ContainsKey(canonical)) brands[canonical] = new(canonical, receipt.BrandResolution.DisplayName!,
                BrandCatalog.NormalizeKey(receipt.BrandResolution.DisplayName), [], 0);
            if (alias != canonical && brands.TryGetValue(alias, out var source)) brands[alias] = source with { MergedIntoId = canonical };
        }
        BrandSelectionSnapshot? Resolve(Guid id)
        {
            if (resolutions.TryGetValue(id, out var selection)) return selection;
            var seen = new HashSet<Guid>(); var cursor = id;
            while (seen.Add(cursor) && brands.TryGetValue(cursor, out var brand))
            {
                if (brand.MergedIntoId is { } target) { cursor = target; continue; }
                return cursor != id ? new(cursor, brand.DisplayName) : null;
            }
            return null;
        }
        GarmentSnapshot Remap(GarmentSnapshot garment) => garment.BrandId is { } id && Resolve(id) is { } selection
            ? garment with { BrandId = selection.BrandId, Brand = selection.DisplayName } : garment;
        string RemapPendingPayload(string payload)
        {
            var obj = JsonNode.Parse(payload)!.AsObject();
            var idKey = obj.Select(p => p.Key).FirstOrDefault(k => k.Equals("BrandId", StringComparison.OrdinalIgnoreCase));
            if (idKey is null || obj[idKey]?.GetValue<Guid>() is not { } id || Resolve(id) is not { } selection)
                return payload;
            var nameKey = obj.Select(p => p.Key).FirstOrDefault(k => k.Equals("Brand", StringComparison.OrdinalIgnoreCase))
                ?? (obj.ContainsKey("id") ? "brand" : "Brand");
            obj[idKey] = JsonValue.Create(selection.BrandId);
            obj[nameKey] = JsonValue.Create(selection.DisplayName);
            return obj.ToJsonString(Json);
        }
        var pending = Outbox.Select(op => op.EntityKind == SyncEntityKind.Garment && op.Kind is SyncOperationKind.Upsert or SyncOperationKind.Delete or SyncOperationKind.Restore
            ? op with { PayloadJson = RemapPendingPayload(op.PayloadJson) } : op).ToArray();
        foreach (var op in pending.Where(o => o.EntityKind == SyncEntityKind.Brand))
        {
            var write = JsonSerializer.Deserialize<BrandWriteSnapshot>(op.PayloadJson, Json)!;
            if (brands.GetValueOrDefault(write.Brand.Id)?.MergedIntoId is null)
                brands[write.Brand.Id] = write.Brand with { Version = brands.GetValueOrDefault(write.Brand.Id)?.Version ?? 0 };
        }
        return this with { Brands = brands, BrandCatalogInitialized = original.BrandCatalogInitialized,
            BrandCatalogRevision = Math.Max(original.BrandCatalogRevision, pull.Changes.Where(c => c.EntityKind == SyncEntityKind.Brand).Select(c => c.ServerRevision).DefaultIfEmpty(0).Max()),
            Garments = Garments.ToDictionary(p => p.Key, p => Remap(p.Value), StringComparer.Ordinal), Outbox = pending };
    }

    private static void MergeBrand(IDictionary<Guid, BrandSnapshot> brands, BrandSnapshot brand)
    {
        if (brand.Id == Guid.Empty || brand.Version < 0 || string.IsNullOrWhiteSpace(brand.DisplayName) || brand.Aliases is null ||
            brand.NormalizedKey != BrandCatalog.NormalizeKey(brand.DisplayName) || brand.MergedIntoId == brand.Id)
            throw new InvalidDataException("La marca sincronizada no es válida.");
        if (!brands.TryGetValue(brand.Id, out var existing) || brand.Version >= existing.Version) brands[brand.Id] = brand;
    }
}
