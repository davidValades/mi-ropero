namespace Wardrobe.Contracts;

public sealed record BrandSnapshot(Guid Id, string DisplayName, string NormalizedKey,
    IReadOnlyList<string> Aliases, long Version, Guid? MergedIntoId = null);

public sealed record BrandCatalogSnapshot(long Revision, IReadOnlyList<BrandSnapshot> Brands);
public sealed record BrandWriteSnapshot(BrandSnapshot Brand, Guid? MergeTargetId = null);
public sealed record BrandSelectionSnapshot(Guid? BrandId, string? DisplayName);

public sealed record BrandMigrationEntry(string GarmentId, string? OriginalName,
    Guid? TargetBrandId, string? TargetName, bool IsSafe);
public sealed record BrandMigrationReport(Guid Id, long SourceRevision,
    IReadOnlyList<BrandMigrationEntry> Entries, string? BackupId, bool Applied = false);
