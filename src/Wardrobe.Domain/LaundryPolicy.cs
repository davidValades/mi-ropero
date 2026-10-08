namespace Wardrobe.Domain;

public static class LaundryPolicy
{
    public static IReadOnlyCollection<ClothingItem> Project(IEnumerable<ClothingItem> items, DateTimeOffset now) =>
        items.Select(i => i.ForAvailabilityEvaluation(now)).ToArray();
    public static Availability EffectiveAvailability(Availability stored, LaundryHold? hold, DateTimeOffset now) =>
        stored == Availability.Laundry && hold is { IsValid: true } && now >= hold.AvailableAtUtc
            ? Availability.Available : stored;
}
