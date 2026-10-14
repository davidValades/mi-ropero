using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Wardrobe.Domain.Brands;

namespace Wardrobe.Api.Application;

public sealed record BrandApplyResult(BrandSnapshot Canonical, IReadOnlyList<BrandSnapshot> Changes);

public interface IBrandCatalogService
{
    Task<BrandCatalogSnapshot> GetAsync(Guid ownerId, CancellationToken ct);
    Task<BrandSelectionSnapshot> ResolveAsync(Guid ownerId, BrandSelectionSnapshot selection, CancellationToken ct);
}

public sealed class BrandCatalogService(WardrobeDbContext db) : IBrandCatalogService
{
    public async Task<BrandCatalogSnapshot> GetAsync(Guid ownerId, CancellationToken ct)
    {
        if (!await db.Owners.AnyAsync(o => o.Id == ownerId, ct)) throw new UnauthorizedAccessException();
        var stored = await db.Brands.AsNoTracking().Where(b => b.OwnerId == ownerId).ToListAsync(ct);
        var brands = stored.Select(ToSnapshot).ToList();
        brands.AddRange(BrandCatalog.Seeds.Where(s => brands.All(b => b.Id != s.Id)).Select(s =>
            new BrandSnapshot(s.Id, s.DisplayName, BrandCatalog.NormalizeKey(s.DisplayName), s.Aliases, 0)));
        var revision = await db.SyncRevisions.Where(r => r.OwnerId == ownerId).MaxAsync(r => (long?)r.Revision, ct) ?? 0;
        return new(revision, brands);
    }

    public async Task<BrandSelectionSnapshot> ResolveAsync(Guid ownerId, BrandSelectionSnapshot selection, CancellationToken ct)
    {
        var catalog = await GetAsync(ownerId, ct);
        if (selection.BrandId is not { } id)
        {
            if (string.IsNullOrWhiteSpace(selection.DisplayName)) return new(null, null);
            var exact = BrandCatalog.ResolveExact(selection.DisplayName, Definitions(catalog));
            return exact is null ? new(null, selection.DisplayName) : new(exact.Id, exact.DisplayName);
        }
        var seen = new HashSet<Guid>();
        while (seen.Add(id))
        {
            var brand = catalog.Brands.SingleOrDefault(b => b.Id == id) ?? throw new ArgumentException("brand_not_found");
            if (brand.MergedIntoId is not { } next) return new(brand.Id, brand.DisplayName);
            id = next;
        }
        throw new ArgumentException("brand_redirect_cycle");
    }

    // Caller owns the enclosing serializable transaction and saves revisions together.
    internal async Task<BrandApplyResult> UpsertAsync(Guid ownerId, BrandWriteSnapshot write, long baseVersion, CancellationToken ct)
    {
        var incoming = write.Brand;
        if (incoming is null || incoming.Id == Guid.Empty || incoming.MergedIntoId is not null ||
            incoming.DisplayName is null || incoming.DisplayName.Length > 128 ||
            incoming.Aliases is null || incoming.Aliases.Count > 16 || incoming.Aliases.Any(a => a is null || a.Length > 128))
            throw new ArgumentException("invalid_brand");
        var key = BrandCatalog.NormalizeKey(incoming.DisplayName);
        if (key.Length == 0 || incoming.NormalizedKey != key) throw new ArgumentException("invalid_brand");
        var aliases = incoming.Aliases.Select(a => a.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (aliases.Any(a => BrandCatalog.NormalizeKey(a).Length == 0)) throw new ArgumentException("invalid_brand");
        var catalog = await GetAsync(ownerId, ct);
        var previous = catalog.Brands.SingleOrDefault(b => b.Id == incoming.Id);
        if (previous is not null && previous.Version != baseVersion || previous is null && baseVersion != 0)
            throw new InvalidOperationException("brand_version_changed");
        if (previous?.MergedIntoId is not null) throw new InvalidOperationException("brand_merged");

        var canonical = BrandCatalog.ResolveExact(incoming.DisplayName, Definitions(catalog));
        Guid? mergeId = write.MergeTargetId;
        if (mergeId is null && previous is null && canonical is not null && canonical.Id != incoming.Id) mergeId = canonical.Id;
        if (mergeId is not null)
        {
            var resolved = await ResolveAsync(ownerId, new(mergeId, null), ct);
            if (resolved.BrandId == incoming.Id) throw new ArgumentException("brand_redirect_cycle");
            var target = catalog.Brands.Single(b => b.Id == resolved.BrandId);
            var old = previous ?? incoming;
            var targetAliases = target.Aliases.Concat(old.Aliases).Append(old.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            await ValidateKeysAsync(ownerId, target.Id, old.Id, target.DisplayName, targetAliases, ct);
            var sourceEntity = await MaterializeAsync(ownerId, old, ct);
            var targetEntity = await MaterializeAsync(ownerId, target, ct);
            sourceEntity.MergedIntoId = target.Id; sourceEntity.Version++;
            targetEntity.AliasesJson = JsonSerializer.Serialize(targetAliases); targetEntity.Version++;
            await AssignKeysAsync(ownerId, target.Id, target.DisplayName, targetAliases, sourceEntity.Id, ct);
            return new(ToSnapshot(targetEntity), [ToSnapshot(sourceEntity), ToSnapshot(targetEntity)]);
        }
        if (canonical is not null && canonical.Id != incoming.Id) throw new ArgumentException("brand_name_exists");
        if (previous is not null && previous.DisplayName != incoming.DisplayName) aliases.Add(previous.DisplayName);
        aliases = aliases.Concat(previous?.Aliases ?? []).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        await ValidateKeysAsync(ownerId, incoming.Id, null, incoming.DisplayName, aliases, ct);
        var entity = await MaterializeAsync(ownerId, previous ?? incoming, ct);
        entity.DisplayName = incoming.DisplayName.Trim(); entity.NormalizedKey = key;
        entity.AliasesJson = JsonSerializer.Serialize(aliases); entity.Version++;
        await AssignKeysAsync(ownerId, entity.Id, entity.DisplayName, aliases, null, ct);
        return new(ToSnapshot(entity), [ToSnapshot(entity)]);
    }

    private async Task<BrandEntity> MaterializeAsync(Guid ownerId, BrandSnapshot snapshot, CancellationToken ct)
    {
        var entity = db.Brands.Local.SingleOrDefault(b => b.OwnerId == ownerId && b.Id == snapshot.Id) ??
            await db.Brands.SingleOrDefaultAsync(b => b.OwnerId == ownerId && b.Id == snapshot.Id, ct);
        if (entity is not null) return entity;
        entity = new() { OwnerId = ownerId, Id = snapshot.Id, DisplayName = snapshot.DisplayName,
            NormalizedKey = snapshot.NormalizedKey, AliasesJson = JsonSerializer.Serialize(snapshot.Aliases), Version = snapshot.Version };
        db.Brands.Add(entity); return entity;
    }

    private async Task ValidateKeysAsync(Guid owner, Guid id, Guid? mergeSource, string name, IEnumerable<string> aliases, CancellationToken ct)
    {
        var keys = aliases.Append(name).Select(BrandCatalog.NormalizeKey).Distinct().ToArray();
        var conflicts = await db.BrandKeys.Where(k => k.OwnerId == owner && keys.Contains(k.NormalizedKey) && k.BrandId != id).ToListAsync(ct);
        if (conflicts.Any(k => k.BrandId != mergeSource)) throw new ArgumentException("brand_alias_exists");
        // Synthesized seeds also reserve their aliases before their first write.
        foreach (var seed in BrandCatalog.Seeds.Where(s => s.Id != id && s.Id != mergeSource))
            if (keys.Any(k => BrandCatalog.ResolveExact(k, [seed]) is not null) &&
                !await db.Brands.AnyAsync(b => b.OwnerId == owner && b.Id == seed.Id && b.MergedIntoId == id, ct))
                throw new ArgumentException("brand_alias_exists");
    }

    private async Task AssignKeysAsync(Guid owner, Guid id, string name, IEnumerable<string> aliases, Guid? mergeSource, CancellationToken ct)
    {
        if (mergeSource is { } source)
            foreach (var key in await db.BrandKeys.Where(k => k.OwnerId == owner && k.BrandId == source).ToListAsync(ct)) key.BrandId = id;
        foreach (var key in aliases.Append(name).Select(BrandCatalog.NormalizeKey).Distinct())
        {
            var existing = db.BrandKeys.Local.SingleOrDefault(k => k.OwnerId == owner && k.NormalizedKey == key) ??
                await db.BrandKeys.SingleOrDefaultAsync(k => k.OwnerId == owner && k.NormalizedKey == key, ct);
            if (existing is null) db.BrandKeys.Add(new() { OwnerId = owner, NormalizedKey = key, BrandId = id });
            else existing.BrandId = id;
        }
    }

    internal static BrandSnapshot ToSnapshot(BrandEntity b) => new(b.Id, b.DisplayName, b.NormalizedKey,
        JsonSerializer.Deserialize<string[]>(b.AliasesJson) ?? [], b.Version, b.MergedIntoId);
    internal static IReadOnlyList<BrandDefinition> Definitions(BrandCatalogSnapshot catalog) => catalog.Brands
        .Where(b => b.MergedIntoId is null).Select(b => new BrandDefinition(b.Id, b.DisplayName, b.Aliases)).ToArray();
}
