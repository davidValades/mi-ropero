using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Web.State;

public sealed class CatalogCoverEntry
{
    public DateOnly Day { get; set; }
    public string? Current { get; set; }
    public HashSet<string> Seen { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>Local cover preference; never changes catalog order or sync state.</summary>
public sealed class CatalogCoverRotation
{
    public Dictionary<WardrobeFamily, CatalogCoverEntry> Entries { get; set; } = [];

    public string? Select(WardrobeFamily family, IReadOnlyList<string> eligibleIds, DateOnly date, bool renew)
    {
        var ids = eligibleIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        if (!Entries.TryGetValue(family, out var entry) || entry is null)
            Entries[family] = entry = new();
        entry.Seen ??= new(StringComparer.Ordinal);
        entry.Seen.IntersectWith(ids);
        if (ids.Length == 0) { entry.Current = null; entry.Day = date; return null; }
        if (entry.Day == date && !renew && entry.Current is not null && ids.Contains(entry.Current, StringComparer.Ordinal)) return entry.Current;
        var next = ids.FirstOrDefault(id => !entry.Seen.Contains(id));
        if (next is null)
        {
            entry.Seen.Clear();
            next = ids.FirstOrDefault(id => id != entry.Current) ?? ids[0];
        }
        entry.Current = next; entry.Day = date; entry.Seen.Add(next);
        return next;
    }

    public static bool IsCoverCandidate(GarmentSnapshot garment) => IsCoverCandidate(garment, TimeProvider.System.GetUtcNow());
    public static bool IsCoverCandidate(GarmentSnapshot garment, DateTimeOffset now) => !garment.IsDeleted &&
        LaundryPolicy.EffectiveAvailability(garment.Availability, garment.Laundry, now) == Availability.Available &&
        garment.Photos.Any(IsStudioFront);

    public static PhotoSnapshot? SelectDisplayPhoto(IEnumerable<PhotoSnapshot> photos)
    {
        ArgumentNullException.ThrowIfNull(photos);
        var candidates = photos.ToArray();
        return candidates.FirstOrDefault(IsStudioFront) ??
            candidates.FirstOrDefault(IsStudioPhoto) ??
            candidates.FirstOrDefault(photo => photo.Role == PhotoRole.Front);
    }

    public static bool IsStudioFront(PhotoSnapshot photo) => photo.Role == PhotoRole.Front && IsStudioPhoto(photo);

    private static bool IsStudioPhoto(PhotoSnapshot photo)
    {
        if (string.IsNullOrWhiteSpace(photo.Sha256) || photo.Sha256 == photo.SourceSha256) return false;
        var path = photo.RelativePath.Replace('\\', '/');
        // Explicit studio path or separate original digest is evidence for older exports.
        if (path.Split('/').Contains("studio", StringComparer.OrdinalIgnoreCase) || !string.IsNullOrWhiteSpace(photo.SourceSha256)) return true;
        // The current desktop sync publishes only studio bytes in the display descriptor;
        // originals retain their source path and are never uploaded as that descriptor.
        return photo.ContentType == "image/webp" && path.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(photo.SourceRelativePath) &&
            !string.Equals(path, photo.SourceRelativePath.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }
}
