using Wardrobe.Domain;

namespace Wardrobe.Contracts;

public sealed record PhotoSnapshot(
    string RelativePath,
    PhotoRole Role,
    string SourceFileName,
    string SourceRelativePath,
    string? Sha256,
    long? Bytes,
    string? ContentType,
    string? SourceSha256 = null,
    long? SourceBytes = null,
    string? SourceContentType = null);

public sealed record GarmentSnapshot(
    string Id,
    string Category,
    string? Subcategory,
    string? Brand,
    string? Model,
    string? Size,
    string? Materials,
    string? Fit,
    string? Colors,
    ColorFamily? PrimaryColor,
    string? SecondaryColors,
    string? Season,
    string? Uses,
    decimal? Price,
    int? PurchaseYear,
    Condition Condition,
    Availability Availability,
    SleeveLength SleeveLength,
    string? Notes,
    bool IsDeleted,
    DateTimeOffset? DeletedAtUtc,
    long Version,
    IReadOnlyList<PhotoSnapshot> Photos,
    GarmentStyleProfile StyleProfile = GarmentStyleProfile.Unknown,
    LaundryHold? Laundry = null,
    Guid? BrandId = null,
    int BrandSelectionProtocol = 0,
    OutfitStyleAttributes? StyleAttributes = null);

public sealed record OutfitSnapshot(
    string Id,
    string Name,
    IReadOnlyList<string> ItemIds,
    bool IsDeleted,
    long Version);

public sealed record FavoriteSnapshot(string ItemId, bool IsFavorite, long Version);

public sealed record WearSnapshot(string ItemId, DateOnly Date, bool IsDeleted, long Version);
