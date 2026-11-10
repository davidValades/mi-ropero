namespace Wardrobe.Domain;

public sealed partial class OutfitTasteProfile
{
    private readonly record struct TasteAttributes(OutfitSlot Slot, ColorFamily Color, GarmentStyleProfile Style,
        GarmentFitProfile Fit, GarmentPattern Pattern, PatternPresence Presence);

    private string[] FeaturesFor(string[] ids)
    {
        var features = ids.SelectMany(id => _featuresById.GetValueOrDefault(id) ?? []).ToHashSet(StringComparer.Ordinal);
        for (var a = 0; a < ids.Length; a++)
            for (var b = a + 1; b < ids.Length; b++)
            {
                if (!_attributes.TryGetValue(ids[a], out var left) || !_attributes.TryGetValue(ids[b], out var right) ||
                    left.Slot == right.Slot || left.Slot == OutfitSlot.Unknown || right.Slot == OutfitSlot.Unknown) continue;
                if (left.Slot > right.Slot) (left, right) = (right, left);
                var roles = $"{left.Slot}>{right.Slot}:";
                if (left.Color != ColorFamily.Unknown && right.Color != ColorFamily.Unknown)
                    features.Add("roles:color:" + roles + left.Color + ":" + right.Color);
                if (left.Style != GarmentStyleProfile.Unknown && right.Style != GarmentStyleProfile.Unknown)
                    features.Add("roles:style:" + roles + left.Style + ":" + right.Style);
                if (left.Fit != GarmentFitProfile.Unknown && right.Fit != GarmentFitProfile.Unknown)
                    features.Add("roles:fit:" + roles + left.Fit + ":" + right.Fit);
                if (KnownPattern(left) && KnownPattern(right))
                    features.Add("roles:pattern:" + roles + left.Pattern + ":" + left.Presence + ":" + right.Pattern + ":" + right.Presence);
            }
        return features.ToArray();
    }

    private static bool KnownPattern(TasteAttributes value) => value.Pattern != GarmentPattern.Unknown &&
        (value.Pattern == GarmentPattern.Solid || value.Presence != PatternPresence.Unknown);
}
