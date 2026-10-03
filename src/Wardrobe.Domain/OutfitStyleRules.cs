namespace Wardrobe.Domain;

public enum OutfitOccasion { Daily = 0, Smart = 1, Sport = 2 }

public static class OutfitOccasionLabels
{
    public static string Label(OutfitOccasion occasion) => occasion switch
    {
        OutfitOccasion.Daily => "Diario",
        OutfitOccasion.Smart => "Arreglado",
        OutfitOccasion.Sport => "Deportivo",
        _ => throw new ArgumentOutOfRangeException(nameof(occasion))
    };
}

public sealed record OutfitStyleAssessment(bool IsCompatible, bool RequiresReview, int AffinityPenalty, string? Reason);

public static class OutfitStyleRules
{
    public static OutfitOccasion DefaultOccasion(GarmentStyleProfile profile) => profile switch
    {
        GarmentStyleProfile.Training => OutfitOccasion.Sport,
        GarmentStyleProfile.SmartCasual or GarmentStyleProfile.Dress => OutfitOccasion.Smart,
        _ when Enum.IsDefined(profile) => OutfitOccasion.Daily,
        _ => throw new ArgumentOutOfRangeException(nameof(profile))
    };

    public static OutfitStyleAssessment Assess(OutfitOccasion occasion, ClothingItem anchor,
        IReadOnlyCollection<ClothingItem> items)
    {
        if (!Enum.IsDefined(occasion)) throw new ArgumentOutOfRangeException(nameof(occasion));
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(items);
        var pieces = items.Prepend(anchor).DistinctBy(item => item.Id).ToArray();
        if (pieces.Any(item => item.StyleProfile == GarmentStyleProfile.Unknown))
            return new(false, true, 0, "Estilo pendiente de revisar. Puedes elegir prendas en Ver todas.");
        if (pieces.Any(item => !Allowed(occasion, item.StyleProfile)))
            return new(false, false, 0, "Alguna pieza no encaja con la ocasión. Puedes mantener tu selección manual.");
        for (var i = 0; i < pieces.Length; i++)
        for (var j = i + 1; j < pieces.Length; j++)
        {
            var first = pieces[i].StyleProfile;
            var second = pieces[j].StyleProfile;
            if (Denied(first, second))
                return new(false, false, 0, "Mezcla deportiva, de playa o arreglada. Puedes mantenerla o ver alternativas.");
        }
        var penalty = pieces.Sum(item => item.StyleProfile == anchor.StyleProfile ? 0 : occasion switch
        {
            OutfitOccasion.Daily => item.StyleProfile is GarmentStyleProfile.Casual or GarmentStyleProfile.SmartCasual ? 1 : 2,
            OutfitOccasion.Smart => 1,
            _ => 0
        });
        return new(true, false, penalty, null);
    }

    private static bool Allowed(OutfitOccasion occasion, GarmentStyleProfile profile) => occasion switch
    {
        OutfitOccasion.Smart => profile is GarmentStyleProfile.SmartCasual or GarmentStyleProfile.Dress,
        OutfitOccasion.Sport => profile == GarmentStyleProfile.Training,
        _ => profile != GarmentStyleProfile.Unknown
    };

    internal static bool Denied(GarmentStyleProfile a, GarmentStyleProfile b) =>
        a == GarmentStyleProfile.Training && b is GarmentStyleProfile.SmartCasual or GarmentStyleProfile.Dress ||
        b == GarmentStyleProfile.Training && a is GarmentStyleProfile.SmartCasual or GarmentStyleProfile.Dress ||
        a == GarmentStyleProfile.Beach && b == GarmentStyleProfile.Dress ||
        b == GarmentStyleProfile.Beach && a == GarmentStyleProfile.Dress;
}
