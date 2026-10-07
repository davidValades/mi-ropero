using Wardrobe.Domain;
using System.Security.Cryptography;

namespace Wardrobe.Persistence.Photos;

public sealed class PrimaryPhotoResolver(StudioApprovalStore approvals, Func<string, bool>? canDisplay = null)
{
    public ResolvedPhoto Resolve(ClothingItem item, string photosRoot, PrimaryPhotoChoice? choice)
    {
        ArgumentNullException.ThrowIfNull(item);
        PrimaryPhotoPreferencesStore.RejectLinks(photosRoot);
        if (choice is not null)
        {
            choice = PrimaryPhotoPreferencesStore.ValidateChoice(item.Id, choice);
            var photo = item.Photos.FirstOrDefault(p => p.RelativePath.Replace('\\', '/').Equals(choice.RelativePath, StringComparison.OrdinalIgnoreCase));
            if (photo is null) throw new IOException("La foto seleccionada ya no pertenece a esta prenda.");
            var selected = Available(item, photo, photosRoot, choice.Variant);
            if (selected is not null) return new(selected, false, null);
        }
        var garments = item.Photos.Where(p => p.Role is PhotoRole.Front or PhotoRole.Back or PhotoRole.Detail)
            .OrderBy(p => p.Role == PhotoRole.Front ? 0 : p.Role == PhotoRole.Back ? 1 : 2).ToArray();
        // Prefer approved studio photos, then available garment originals. Never default to a label.
        foreach (var variant in new[] { PhotoVariant.Studio, PhotoVariant.Original })
            foreach (var photo in garments)
            {
                var path = Available(item, photo, photosRoot, variant);
                if (path is not null) return new(path, choice is not null,
                    choice is null ? null : "La foto elegida no está disponible. Se muestra una alternativa; tu elección se conserva.");
            }
        return new(null, choice is not null, "No hay una foto de la prenda disponible.");
    }

    private string? Available(ClothingItem item, ClothingPhoto photo, string root, PhotoVariant variant)
    {
        var choice = PrimaryPhotoPreferencesStore.ValidateChoice(item.Id, new(photo.RelativePath, variant));
        var parts = choice.RelativePath.Split('/');
        var path = variant == PhotoVariant.Original ? Path.Combine(root, parts[0], parts[1]) : Path.Combine(root, parts[0], "studio", parts[1]);
        PrimaryPhotoPreferencesStore.RejectLinks(path);
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length == 0) return null;
            if (variant == PhotoVariant.Studio)
            {
                var status = approvals.GetStatus(choice.RelativePath, Convert.ToHexString(SHA256.HashData(stream)));
                if (status is not (StudioApprovalStatus.Approved or StudioApprovalStatus.LegacyApproved)) return null;
            }
            return canDisplay is null || canDisplay(path) ? path : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
}
