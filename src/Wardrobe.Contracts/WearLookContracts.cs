namespace Wardrobe.Contracts;

/// <summary>
/// Captures the ordered garments worn on a date independently of the source outfit.
/// Callers must reject blank or duplicate item IDs before creating a snapshot.
/// </summary>
public sealed record WearLookSnapshot(
    Guid Id,
    DateOnly Date,
    IReadOnlyList<string> ItemIds,
    string? SourceOutfitId,
    string? SourceOutfitName,
    long Version,
    bool IsDeleted)
{
    public IReadOnlyList<string> ItemIds { get; } = Array.AsReadOnly(
        (ItemIds ?? throw new ArgumentNullException(nameof(ItemIds))).ToArray());
}
