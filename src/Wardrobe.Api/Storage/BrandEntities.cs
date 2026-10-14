namespace Wardrobe.Api.Storage;

public sealed class BrandEntity
{
    public Guid OwnerId { get; set; }
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = "";
    public string NormalizedKey { get; set; } = "";
    public string AliasesJson { get; set; } = "[]";
    public long Version { get; set; }
    public Guid? MergedIntoId { get; set; }
}

public sealed class BrandKeyEntity
{
    public Guid OwnerId { get; set; }
    public string NormalizedKey { get; set; } = "";
    public Guid BrandId { get; set; }
}

public sealed class BrandMigrationEntity
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public long SourceRevision { get; set; }
    public string ReportJson { get; set; } = "";
    public string? BackupJson { get; set; }
    public string? BackupSha256 { get; set; }
    public bool Applied { get; set; }
}
