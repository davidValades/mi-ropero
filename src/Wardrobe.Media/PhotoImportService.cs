using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Wardrobe.Domain;

namespace Wardrobe.Media;

public sealed record ImportedPhoto(ClothingPhoto Photo, string LocalSourcePath, string StudioPath);

public sealed class PhotoImportService
{
    public IReadOnlyList<ImportedPhoto> Import(
        string itemId,
        string photosRoot,
        IEnumerable<string> sourcePaths,
        IEnumerable<ClothingPhoto>? existingPhotos = null)
    {
        if (string.IsNullOrWhiteSpace(itemId)) throw new ArgumentException("El identificador es obligatorio.", nameof(itemId));
        if (string.IsNullOrWhiteSpace(photosRoot)) throw new ArgumentException("La raíz de fotos es obligatoria.", nameof(photosRoot));

        var existing = existingPhotos?.ToList() ?? [];
        var usedNames = existing
            .Select(photo => Path.GetFileName(photo.RelativePath))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var usedRoles = existing.Select(photo => photo.Role).ToHashSet();
        var imported = new List<ImportedPhoto>();
        var itemDirectory = Path.Combine(photosRoot, itemId);
        Directory.CreateDirectory(itemDirectory);

        foreach (var sourcePath in sourcePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!File.Exists(sourcePath)) throw new FileNotFoundException("No se encontró la foto seleccionada.", sourcePath);

            var fullSourcePath = Path.GetFullPath(sourcePath);
            var sourceFileName = Path.GetFileName(fullSourcePath);
            var role = GuessRole(sourceFileName, usedRoles);
            var fileName = NextFileName(role, usedNames);
            var localSourcePath = Path.Combine(itemDirectory, fileName);
            CopyAsWebp(fullSourcePath, localSourcePath, role);

            var relativePath = Path.Combine(itemId, fileName).Replace(Path.DirectorySeparatorChar, '/');
            var sourceRelativePath = $"external/{itemId}/{sourceFileName}";
            var photo = new ClothingPhoto(relativePath, role, sourceFileName, sourceRelativePath);
            imported.Add(new ImportedPhoto(
                photo,
                localSourcePath,
                Path.Combine(itemDirectory, "studio", fileName)));
            usedNames.Add(fileName);
            if (role is PhotoRole.Front or PhotoRole.Back or PhotoRole.Label) usedRoles.Add(role);
        }

        return imported;
    }

    private static PhotoRole GuessRole(string fileName, ISet<PhotoRole> usedRoles)
    {
        var normalized = Path.GetFileNameWithoutExtension(fileName).ToLowerInvariant();
        if (ContainsAny(normalized, "front", "frontal", "delante")) return PhotoRole.Front;
        if (ContainsAny(normalized, "back", "trasera", "detras", "detrás")) return PhotoRole.Back;
        if (ContainsAny(normalized, "label", "etiqueta", "tag")) return PhotoRole.Label;
        if (ContainsAny(normalized, "detail", "detalle")) return PhotoRole.Detail;
        if (!usedRoles.Contains(PhotoRole.Front)) return PhotoRole.Front;
        if (!usedRoles.Contains(PhotoRole.Label)) return PhotoRole.Label;
        return PhotoRole.Detail;
    }

    private static string NextFileName(PhotoRole role, ISet<string> usedNames)
    {
        var stem = role switch
        {
            PhotoRole.Front => "front",
            PhotoRole.Back => "back",
            PhotoRole.Label => "label",
            _ => "detail"
        };
        var simpleName = $"{stem}.webp";
        if (role is PhotoRole.Front or PhotoRole.Back)
        {
            if (!usedNames.Contains(simpleName)) return simpleName;
        }
        else
        {
            var firstName = $"{stem}-01.webp";
            if (!usedNames.Contains(firstName)) return firstName;
        }

        for (var index = 2; ; index++)
        {
            var candidate = $"{stem}-{index:00}.webp";
            if (!usedNames.Contains(candidate)) return candidate;
        }
    }

    private static void CopyAsWebp(string sourcePath, string destinationPath, PhotoRole role)
    {
        using var image = Image.Load<Rgba32>(sourcePath);
        image.Mutate(context => context.AutoOrient());
        image.Save(destinationPath, new WebpEncoder { Quality = role == PhotoRole.Label ? 96 : 88 });
    }

    private static bool ContainsAny(string value, params string[] terms) => terms.Any(value.Contains);
}
