using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Wardrobe.Domain.Brands;

namespace Wardrobe.Api.Application;

public interface IBrandMigrationService
{
    Task<BrandMigrationReport> PreviewAsync(Guid ownerId, CancellationToken ct);
    Task<BrandMigrationReport> GetReportAsync(Guid ownerId, Guid reportId, CancellationToken ct);
    Task<BrandMigrationReport> ApplyAsync(Guid ownerId, Guid reportId, CancellationToken ct);
}

public sealed class BrandMigrationService(WardrobeDbContext db, IClock clock) : IBrandMigrationService
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    public async Task<BrandMigrationReport> PreviewAsync(Guid ownerId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var catalog = await new BrandCatalogService(db).GetAsync(ownerId, ct);
        var definitions = BrandCatalogService.Definitions(catalog);
        var entries = new List<BrandMigrationEntry>();
        var unknown = new Dictionary<string, (Guid Id, string Name)>();
        var states = await db.EntityStates.AsNoTracking().Where(s => s.OwnerId == ownerId && s.EntityKind == SyncEntityKind.Garment).OrderBy(s => s.EntityId).ToListAsync(ct);
        foreach (var state in states)
        {
            var item = JsonSerializer.Deserialize<GarmentSnapshot>(state.PayloadJson, Json)!;
            if (item.BrandId is not null || string.IsNullOrWhiteSpace(item.Brand)) continue;
            var exact = BrandCatalog.ResolveExact(item.Brand, definitions);
            if (exact is not null) entries.Add(new(item.Id, item.Brand, exact.Id, exact.DisplayName, true));
            else
            {
                var key = BrandCatalog.NormalizeKey(item.Brand);
                if (key.Length == 0 || item.Brand.Length > 128 || BrandSearch.Suggest(item.Brand, definitions).Count > 0)
                    entries.Add(new(item.Id, item.Brand, null, null, false));
                else
                {
                    if (!unknown.TryGetValue(key, out var candidate)) unknown[key] = candidate = (Guid.NewGuid(), item.Brand.Trim());
                    entries.Add(new(item.Id, item.Brand, candidate.Id, candidate.Name, true));
                }
            }
        }
        var report = new BrandMigrationReport(Guid.NewGuid(), catalog.Revision, entries, null);
        db.BrandMigrations.Add(new() { Id = report.Id, OwnerId = ownerId, SourceRevision = report.SourceRevision, ReportJson = JsonSerializer.Serialize(report, Json) });
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return report;
    }

    public async Task<BrandMigrationReport> GetReportAsync(Guid ownerId, Guid reportId, CancellationToken ct)
    {
        var record = await FindReportAsync(ownerId, reportId, ct);
        return JsonSerializer.Deserialize<BrandMigrationReport>(record.ReportJson, Json)!;
    }

    public async Task<BrandMigrationReport> ApplyAsync(Guid ownerId, Guid reportId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var record = await FindReportAsync(ownerId, reportId, ct);
        var report = JsonSerializer.Deserialize<BrandMigrationReport>(record.ReportJson, Json)!;
        if (record.Applied) { await tx.CommitAsync(ct); return report; }
        var revision = await db.SyncRevisions.Where(r => r.OwnerId == ownerId).MaxAsync(r => (long?)r.Revision, ct) ?? 0;
        if (revision != record.SourceRevision) throw new InvalidOperationException("El armario ha cambiado. Genera una revisión nueva antes de migrar.");
        var states = await db.EntityStates.Where(s => s.OwnerId == ownerId).OrderBy(s => s.EntityId).ToListAsync(ct);
        var brands = await db.Brands.Where(b => b.OwnerId == ownerId).ToListAsync(ct);
        // Recoverable owner-scoped snapshot; no credentials or other owners are copied.
        record.BackupJson = JsonSerializer.Serialize(new { States = states, Brands = brands,
            Keys = await db.BrandKeys.Where(k => k.OwnerId == ownerId).ToListAsync(ct), Revision = revision }, Json);
        record.BackupSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(record.BackupJson)));
        using (JsonDocument.Parse(record.BackupJson)) { }
        await db.SaveChangesAsync(ct);

        var catalog = new BrandCatalogService(db);
        foreach (var entry in report.Entries.Where(e => e.IsSafe && e.TargetBrandId is not null))
        {
            var state = states.Single(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == entry.GarmentId);
            var item = JsonSerializer.Deserialize<GarmentSnapshot>(state.PayloadJson, Json)!;
            if (item.BrandId is not null || item.Brand != entry.OriginalName) throw new InvalidOperationException("La prenda ha cambiado desde la revisión.");
            var definition = BrandCatalog.Seeds.SingleOrDefault(s => s.Id == entry.TargetBrandId);
            var target = new BrandSnapshot(entry.TargetBrandId!.Value, entry.TargetName!, BrandCatalog.NormalizeKey(entry.TargetName), definition?.Aliases ?? [], 0);
            if (!await db.Brands.AnyAsync(b => b.OwnerId == ownerId && b.Id == target.Id, ct))
            {
                var change = await catalog.UpsertAsync(ownerId, new(target), 0, ct);
                foreach (var brand in change.Changes)
                {
                    var brandRevision = await NextRevisionAsync(ct);
                    db.SyncRevisions.Add(new() { Revision = brandRevision, OwnerId = ownerId, OperationId = reportId,
                        EntityKind = SyncEntityKind.Brand, EntityId = brand.Id.ToString("D"), Kind = SyncOperationKind.Upsert,
                        EntityVersion = brand.Version, AcceptedAtUtc = clock.UtcNow, PayloadJson = JsonSerializer.Serialize(brand, Json) });
                    await db.SaveChangesAsync(ct);
                }
            }
            var selection = await catalog.ResolveAsync(ownerId, new(target.Id, target.DisplayName), ct);
            state.Version++; state.LastServerRevision = await NextRevisionAsync(ct);
            state.PayloadJson = BrandPayload.Replace(state.PayloadJson, selection, state.Version, protocol: 1);
            db.SyncRevisions.Add(new() { Revision = state.LastServerRevision, OwnerId = ownerId, OperationId = reportId,
                EntityKind = SyncEntityKind.Garment, EntityId = state.EntityId,
                Kind = state.IsDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
                EntityVersion = state.Version, AcceptedAtUtc = clock.UtcNow, PayloadJson = state.PayloadJson });
            await db.SaveChangesAsync(ct);
        }
        report = report with { BackupId = record.Id.ToString("D"), Applied = true };
        record.Applied = true; record.ReportJson = JsonSerializer.Serialize(report, Json);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); return report;
    }

    private async Task<BrandMigrationEntity> FindReportAsync(Guid ownerId, Guid id, CancellationToken ct) =>
        await db.BrandMigrations.SingleOrDefaultAsync(m => m.Id == id && m.OwnerId == ownerId, ct)
        ?? throw new UnauthorizedAccessException("La revisión no pertenece a este armario.");
    private async Task<long> NextRevisionAsync(CancellationToken ct) =>
        (await db.SyncRevisions.MaxAsync(r => (long?)r.Revision, ct) ?? 0) + 1;
}
