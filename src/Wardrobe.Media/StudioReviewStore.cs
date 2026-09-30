namespace Wardrobe.Media;

public sealed record StudioReviewEntry(string RelativeSourcePath, string Reason);

public sealed class StudioReviewStore
{
    private const string ReportFileName = "studio-review.md";

    public IReadOnlyList<StudioReviewEntry> Load(string photosRoot)
    {
        var reportPath = Path.Combine(GetRoot(photosRoot), ReportFileName);
        if (!File.Exists(reportPath)) return [];

        var entries = new List<StudioReviewEntry>();
        foreach (var line in File.ReadLines(reportPath))
        {
            if (!line.StartsWith("- `", StringComparison.Ordinal)) continue;
            var closingTick = line.IndexOf('`', 3);
            if (closingTick < 0) continue;
            var separator = line.IndexOf(" — ", closingTick, StringComparison.Ordinal);
            if (separator < 0) continue;

            var relativePath = line[3..closingTick];
            var reason = line[(separator + 3)..].Trim();
            if (!string.IsNullOrWhiteSpace(relativePath) && !string.IsNullOrWhiteSpace(reason))
                entries.Add(new StudioReviewEntry(relativePath, reason));
        }

        return entries;
    }

    public void Approve(string photosRoot, string relativeSourcePath)
    {
        var root = GetRoot(photosRoot);
        var normalizedPath = ValidateSourcePath(root, relativeSourcePath, requireExisting: false);
        var remaining = Load(root)
            .Where(entry => !PathsEqual(entry.RelativeSourcePath, normalizedPath))
            .ToList();
        Save(root, remaining);
    }

    public void Replace(string photosRoot, IReadOnlyCollection<StudioReviewEntry> entries)
    {
        var root = GetRoot(photosRoot);
        foreach (var entry in entries) ValidateSourcePath(root, entry.RelativeSourcePath, requireExisting: false);
        Save(root, entries);
    }

    public void DeleteLocalSource(string photosRoot, string relativeSourcePath)
    {
        var root = GetRoot(photosRoot);
        var normalizedPath = ValidateSourcePath(root, relativeSourcePath, requireExisting: true);
        var reviews = Load(root);
        if (!reviews.Any(entry => PathsEqual(entry.RelativeSourcePath, normalizedPath)))
            throw new InvalidOperationException("La foto no está pendiente de revisión manual.");

        var fullPath = Path.Combine(root, normalizedPath.Replace('/', Path.DirectorySeparatorChar));
        File.Delete(fullPath);
        Save(root, reviews.Where(entry => !PathsEqual(entry.RelativeSourcePath, normalizedPath)).ToList());
    }

    private static string GetRoot(string photosRoot)
    {
        if (string.IsNullOrWhiteSpace(photosRoot))
            throw new ArgumentException("La raíz de fotos es obligatoria.", nameof(photosRoot));
        return Path.GetFullPath(photosRoot);
    }

    private static string ValidateSourcePath(string root, string relativeSourcePath, bool requireExisting)
    {
        if (string.IsNullOrWhiteSpace(relativeSourcePath))
            throw new ArgumentException("La ruta relativa de la fuente es obligatoria.", nameof(relativeSourcePath));
        if (Path.IsPathRooted(relativeSourcePath))
            throw new ArgumentException("Solo se permiten rutas relativas dentro de la raíz de fotos.", nameof(relativeSourcePath));

        var normalized = relativeSourcePath.Replace('/', Path.DirectorySeparatorChar).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(root, normalized));
        var rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("La fuente debe estar dentro de la raíz de fotos.", nameof(relativeSourcePath));

        var relative = Path.GetRelativePath(root, fullPath);
        var parts = relative.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        var extension = Path.GetExtension(relative);
        if (parts.Length != 2 || parts[0].Equals("studio", StringComparison.OrdinalIgnoreCase) ||
            !(extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) || extension.Equals(".webp", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Solo se pueden gestionar fuentes de imagen de primer nivel dentro de una prenda.", nameof(relativeSourcePath));
        if (File.Exists(fullPath) && File.GetAttributes(fullPath).HasFlag(FileAttributes.ReparsePoint))
            throw new ArgumentException("No se pueden gestionar enlaces o puntos de reanálisis.", nameof(relativeSourcePath));
        if (requireExisting && !File.Exists(fullPath))
            throw new FileNotFoundException("No se encontró la copia local de la fuente.", fullPath);

        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    private static void Save(string root, IReadOnlyCollection<StudioReviewEntry> entries)
    {
        var reportPath = Path.Combine(root, ReportFileName);
        if (entries.Count == 0)
        {
            if (File.Exists(reportPath)) File.Delete(reportPath);
            return;
        }

        var report = new List<string>
        {
            "# Revisión manual de fotos",
            "",
            "Estas imágenes conservan una salida de estudio, pero necesitan una decisión manual antes de eliminar las fuentes.",
            ""
        };
        report.AddRange(entries.OrderBy(entry => entry.RelativeSourcePath, StringComparer.OrdinalIgnoreCase)
            .Select(entry => $"- `{entry.RelativeSourcePath}` — {entry.Reason}"));
        var pending = reportPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllLines(pending, report);
            File.Move(pending, reportPath, overwrite: true);
        }
        finally { if (File.Exists(pending)) File.Delete(pending); }
    }

    private static bool PathsEqual(string first, string second) =>
        string.Equals(first.Replace('\\', '/'), second.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
