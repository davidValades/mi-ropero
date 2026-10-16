namespace Wardrobe.Domain;

public enum FootwearProfile { Unknown = 0, Training, Urban, Minimalist, DressShoe, Loafer, Boot, Sandal }
public enum GarmentPattern { Unknown = 0, Solid, Stripes, Checks, Print, Other }
public enum PatternPresence { Unknown = 0, Subtle, Bold }
public enum GarmentFitProfile { Unknown = 0, Fitted, Regular, Relaxed, Oversized }

public sealed record OutfitStyleAttributes(FootwearProfile Footwear, GarmentPattern Pattern,
    PatternPresence PatternPresence, GarmentFitProfile Fit)
{
    public static OutfitStyleAttributes Unknown { get; } = new(FootwearProfile.Unknown, GarmentPattern.Unknown,
        PatternPresence.Unknown, GarmentFitProfile.Unknown);
    public void Validate()
    {
        if (!Enum.IsDefined(Footwear)) throw new ArgumentOutOfRangeException(nameof(Footwear));
        if (!Enum.IsDefined(Pattern)) throw new ArgumentOutOfRangeException(nameof(Pattern));
        if (!Enum.IsDefined(PatternPresence)) throw new ArgumentOutOfRangeException(nameof(PatternPresence));
        if (!Enum.IsDefined(Fit)) throw new ArgumentOutOfRangeException(nameof(Fit));
    }
}
