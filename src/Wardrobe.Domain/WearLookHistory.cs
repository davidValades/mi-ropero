namespace Wardrobe.Domain;

public sealed record WearLookEntry
{
    public WearLookEntry(Guid id, DateOnly date, IReadOnlyList<string> itemIds, string? sourceOutfitId, string? sourceOutfitName)
    {
        Id = id;
        Date = date;
        ArgumentNullException.ThrowIfNull(itemIds);
        ItemIds = Array.AsReadOnly(itemIds.ToArray());
        SourceOutfitId = sourceOutfitId;
        SourceOutfitName = sourceOutfitName;
    }

    public Guid Id { get; }
    public DateOnly Date { get; }
    public IReadOnlyList<string> ItemIds { get; }
    public string? SourceOutfitId { get; }
    public string? SourceOutfitName { get; }
}

public static class WearLookHistory
{
    public static IReadOnlyList<WearLookEntry> ForMonth(IEnumerable<WearLookEntry> looks, DateOnly month)
    {
        ArgumentNullException.ThrowIfNull(looks);
        // Stable ordering retains the caller's order for looks on the same day.
        return Array.AsReadOnly(looks.Where(x => x.Date.Year == month.Year && x.Date.Month == month.Month)
            .OrderBy(x => x.Date).ToArray());
    }
}
