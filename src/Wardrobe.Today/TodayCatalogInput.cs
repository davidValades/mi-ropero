using Wardrobe.Domain;

namespace Wardrobe.Today;

public sealed record TodaySavedOutfit(string Id, IReadOnlyList<string> ItemIds);
public sealed record TodayCatalogInput(Guid ProfileId, string Fingerprint,
    IReadOnlyList<ClothingItem> Garments, IReadOnlyList<TodaySavedOutfit> SavedOutfits)
{
    public IReadOnlyList<WearEntry> History { get; init; } = [];
    public IReadOnlyList<WearLookEntry> WornLooks { get; init; } = [];
    public IReadOnlyCollection<ClothingItem>? LearningWardrobe { get; init; }
    public IReadOnlyList<OutfitPreference> Preferences { get; init; } = [];
}
