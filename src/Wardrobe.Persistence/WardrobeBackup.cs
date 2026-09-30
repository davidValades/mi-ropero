using System.IO.Compression;

namespace Wardrobe.Persistence;

public sealed record WardrobePhotoPair(string ItemId, string RelativePath, string OriginalPath, string StudioPath);

public static class WardrobeBackup
{
    public static IReadOnlyList<WardrobePhotoPair> EnumeratePhotoPairs(
        WardrobeStore store,
        string photosRoot,
        bool requireOriginalAndStudio)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (!Directory.Exists(photosRoot)) throw new DirectoryNotFoundException("No existe la carpeta de fotografías.");

        var root = Path.GetFullPath(photosRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var pairs = new List<WardrobePhotoPair>();
        foreach (var item in store.GetAll(includeDeleted: true))
        {
            foreach (var photo in item.Photos)
            {
                if (Path.IsPathRooted(photo.RelativePath))
                    throw new IOException("Una referencia fotográfica no es relativa al catálogo.");

                var original = Path.GetFullPath(Path.Combine(photosRoot, photo.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!original.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Una referencia fotográfica está fuera de la carpeta del catálogo.");

                var studio = Path.Combine(Path.GetDirectoryName(original)!, "studio", Path.GetFileName(original));
                if (!File.Exists(original) && !File.Exists(studio))
                    throw new IOException($"Falta la foto {photo.RelativePath}, tanto original como de estudio. Revisa la carpeta antes de hacer la copia.");
                if (requireOriginalAndStudio && (!File.Exists(original) || !File.Exists(studio)))
                    throw new IOException($"Falta una versión original o de estudio para {photo.RelativePath}. Completa ambas antes de migrar.");

                pairs.Add(new WardrobePhotoPair(item.Id, photo.RelativePath.Replace('\\', '/'), original, studio));
            }
        }

        return pairs;
    }

    public static string Create(WardrobeStore store, string photosRoot, string backupDirectory)
    {
        if (!Directory.Exists(photosRoot)) throw new DirectoryNotFoundException("No existe la carpeta de fotografías.");
        var photos = Path.GetFullPath(photosRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var destination = Path.GetFullPath(backupDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (destination.StartsWith(photos, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("La copia debe guardarse fuera de la carpeta de fotos.");
        Directory.CreateDirectory(destination);
        var name = $"MiRopero-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var snapshot = Path.Combine(destination, name + ".db.tmp");
        var pending = Path.Combine(destination, name + ".zip.partial");
        var final = Path.Combine(destination, name + ".zip");
        try
        {
            store.CreateSnapshot(snapshot);
            var snapshotStore = new WardrobeStore(snapshot);
            _ = EnumeratePhotoPairs(snapshotStore, photosRoot, requireOriginalAndStudio: false);
            using (var file = new FileStream(pending, FileMode.CreateNew, FileAccess.Write))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                archive.CreateEntryFromFile(snapshot, "wardrobe.db");
                foreach (var photo in Directory.EnumerateFiles(photosRoot, "*", SearchOption.AllDirectories))
                    archive.CreateEntryFromFile(photo, "photos/" + Path.GetRelativePath(photosRoot, photo).Replace('\\', '/'), CompressionLevel.Fastest);
                using var manifest = new StreamWriter(archive.CreateEntry("LEEME.txt").Open());
                manifest.WriteLine("Mi Ropero · copia local\nIncluye catálogo SQLite, favoritos, usos, papelera y fotos originales/de estudio.\nPara recuperar la copia: cierra la app, conserva aparte tus datos actuales y extrae wardrobe.db y photos en data/wardrobe.\nNo mezcles dos catálogos ni sobrescribas datos sin conservar una copia previa.");
            }
            File.Move(pending, final);
            return final;
        }
        finally
        {
            if (File.Exists(snapshot)) File.Delete(snapshot);
            if (File.Exists(pending)) File.Delete(pending);
        }
    }
}
