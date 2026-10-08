namespace Wardrobe.Domain;

public static class LaundryPolicy
{
    public static Availability EffectiveAvailability(Availability stored, LaundryHold? hold, DateTimeOffset now) =>
        stored == Availability.Laundry && hold is { IsValid: true } && now >= hold.AvailableAtUtc
            ? Availability.Available : stored;
}
