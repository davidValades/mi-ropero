using Wardrobe.Contracts;
using Wardrobe.Domain.Brands;
using Wardrobe.Web.Offline;
using System.Security.Cryptography;
using System.Text;

namespace Wardrobe.Web.State;

public sealed partial class PwaWardrobeState
{
    internal static IReadOnlyList<BrandSnapshot> CatalogFor(LocalWardrobeState state)
    {
        var catalog = state.Brands.Values.Concat(
        Wardrobe.Domain.Brands.BrandCatalog.Seeds.Where(s => !state.Brands.ContainsKey(s.Id)).Select(s =>
            new BrandSnapshot(s.Id, s.DisplayName, Wardrobe.Domain.Brands.BrandCatalog.NormalizeKey(s.DisplayName), s.Aliases, 0))).ToList();
        var keys = catalog.SelectMany(b => b.Aliases.Append(b.DisplayName))
            .Select(Wardrobe.Domain.Brands.BrandCatalog.NormalizeKey).ToHashSet(StringComparer.Ordinal);
        foreach (var group in state.Garments.Values.Where(g => !g.IsDeleted && !string.IsNullOrWhiteSpace(g.Brand) && g.Brand!.Trim().Length <= 128)
                     .GroupBy(g => Wardrobe.Domain.Brands.BrandCatalog.NormalizeKey(g.Brand)).Where(g => g.Key.Length > 0))
        {
            if (keys.Contains(group.Key)) continue;
            var name = group.Select(g => g.Brand!.Trim()).GroupBy(n => n, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
            // Stable within one device, distinct between offline creators. The server then
            // reconciles equivalent names rather than treating a second creator as a stale edit.
            var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"wardrobe-legacy-brand:{state.DeviceId.GetValueOrDefault():D}:{group.Key}"));
            var id = new Guid(bytes.AsSpan(0, 16));
            if (!catalog.Any(b => b.Id == id)) catalog.Add(new(id, name, group.Key, [], 0));
            keys.Add(group.Key);
        }
        return catalog;
    }
    public IReadOnlyList<BrandSnapshot> BrandCatalog => CatalogFor(Local);
    public IReadOnlyList<GarmentSnapshot> DisplayGarments => Local.Garments.Values.Select(g => BrandDisplayResolver.Resolve(g, Local.Brands)).ToArray();
    public IReadOnlyDictionary<Guid, int> BrandUsage
    {
        get
        {
            var catalog = BrandCatalog;
            var definitions = catalog.Where(b => b.MergedIntoId is null).Select(b => new BrandDefinition(b.Id, b.DisplayName, b.Aliases)).ToArray();
            var byId = catalog.ToDictionary(b => b.Id);
            return Local.Garments.Values.Where(g => !g.IsDeleted).Select(g => (g.BrandId is { } id
                    ? BrandDisplayResolver.ResolveId(id, byId)?.Id : null)
                    ?? Wardrobe.Domain.Brands.BrandCatalog.ResolveExact(g.Brand, definitions)?.Id)
                .Where(id => id is not null).GroupBy(id => id!.Value).ToDictionary(g => g.Key, g => g.Count());
        }
    }

    private LocalWardrobeState QueueNewBrand(LocalWardrobeState current, GarmentSnapshot resolved, BrandSelectionSession? session,
        Guid operationId, Guid device)
    {
        if (session?.PendingNewBrand is not { } brand || resolved.BrandId != brand.Id || current.Brands.ContainsKey(brand.Id) ||
            Wardrobe.Domain.Brands.BrandCatalog.Seeds.Any(b => b.Id == brand.Id)) return current;
        var operation = NewOperation(current, operationId, device, SyncEntityKind.Brand, brand.Id.ToString("D"),
            SyncOperationKind.Upsert, 0, new BrandWriteSnapshot(brand));
        return current with { Outbox = [.. current.Outbox, operation] };
    }

    private static GarmentSnapshot ResolveSelection(LocalWardrobeState current, GarmentSnapshot submitted, BrandSelectionSession? session)
    {
        if (session?.HasChanges != true) return submitted;
        var catalog = CatalogFor(current); var byId = catalog.ToDictionary(b => b.Id);
        if (submitted.BrandId is not { } id) return submitted;
        var found = BrandDisplayResolver.ResolveId(id, byId);
        if (session.PendingNewBrand is not null)
        {
            var exact = Wardrobe.Domain.Brands.BrandCatalog.ResolveExact(submitted.Brand,
                catalog.Where(b => b.MergedIntoId is null).Select(b => new BrandDefinition(b.Id, b.DisplayName, b.Aliases)).ToArray());
            if (exact is not null) found = byId[exact.Id];
        }
        if (found is null && session.PendingNewBrand?.Id != id)
            throw new InvalidOperationException("Esta marca ya no está disponible. Selecciónala de nuevo.");
        return found is null ? submitted : submitted with { BrandId = found.Id, Brand = found.DisplayName };
    }
}
