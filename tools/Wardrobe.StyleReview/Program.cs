using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.Domain;
using Wardrobe.Persistence;

namespace Wardrobe.StyleReview;

public static class StyleReviewCli
{
    public static int Main(string[] args) => Run(args, Console.Out);
    public static int Run(string[] args, TextWriter output)
    {
        try
        {
            if (args.Length == 0 || args[0] is not ("export" or "check" or "apply")) throw new ArgumentException("Usa export, check o apply.");
            var options = ParseOptions(args[1..]);
            var database = Path.GetFullPath(Required(options, "--database"));
            if (!File.Exists(database)) throw new FileNotFoundException("No existe el catálogo indicado.");
            if (args[0] == "export")
            {
                var destination = Path.GetFullPath(Required(options, "--output"));
                if (options.GetValueOrDefault("--snapshot-output") is { } snapshotPath)
                {
                    var snapshot = Path.GetFullPath(snapshotPath);
                    if (string.Equals(snapshot, destination, StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Usa archivos distintos para copia y manifiesto.");
                    new WardrobeStore(database).CreateReadOnlySnapshot(snapshot);
                    VerifySnapshot(snapshot);
                    database = snapshot;
                }
                var entries = ReadCatalog(database).Select(item => new StyleReviewEntry(item.Id, StyleReviewFingerprint.For(item), GarmentStyleProfile.Unknown, "")).ToArray();
                // Never overwrite an existing review or another file accidentally.
                using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write);
                JsonSerializer.Serialize(stream, entries, StyleReviewManifest.JsonOptions);
                output.WriteLine($"Exportadas {entries.Length} prendas sin clasificar.");
                return 0;
            }
            var manifest = StyleReviewManifest.Read(Required(options, "--manifest"));
            var current = ReadCatalog(database).ToDictionary(item => item.Id, StringComparer.Ordinal);
            if (args[0] == "check")
            {
                var divergent = false;
                foreach (var entry in manifest)
                {
                    var status = Status(current.GetValueOrDefault(entry.ItemId), entry);
                    output.WriteLine($"{entry.ItemId}: {status}");
                    divergent |= status is "Stale" or "Missing";
                }
                return divergent ? 2 : 0;
            }
            if (!options.ContainsKey("--confirm")) throw new ArgumentException("Apply requiere --confirm tras guardar y cerrar Mi Ropero.");
            foreach (var process in Process.GetProcessesByName("Wardrobe.App"))
            {
                using (process) throw new InvalidOperationException("Cierra Mi Ropero antes de aplicar la revisión.");
            }
            var backupDirectory = Path.GetFullPath(Required(options, "--backup-directory"));
            Directory.CreateDirectory(backupDirectory);
            var backup = Path.Combine(backupDirectory, $"style-review-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.db");
            var store = new WardrobeStore(database);
            store.CreateReadOnlySnapshot(backup);
            VerifySnapshot(backup);
            output.WriteLine("Backup verificado: " + backup);
            // Schema upgrade is authorized only for apply, and only AFTER backup.
            store.Initialize();
            var failed = false;
            foreach (var entry in manifest)
            {
                if (Pending(entry)) { output.WriteLine(entry.ItemId + ": Pending (sin cambios)"); continue; }
                var result = store.TrySetStyleProfile(entry.ItemId, entry.ExpectedFingerprint, entry.Profile);
                output.WriteLine($"{entry.ItemId}: {result}" + (result == StyleProfileApplyResult.AlreadyApplied ? " (perfil igual; no confirma otros metadatos)" : ""));
                failed |= result is StyleProfileApplyResult.Stale or StyleProfileApplyResult.Missing;
            }
            return failed ? 2 : 0;
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException or SqliteException or JsonException)
        {
            output.WriteLine("No se aplicó la revisión completa: " + exception.Message);
            return 1;
        }
    }

    public static IReadOnlyList<ClothingItem> ReadCatalog(string database)
    {
        var scratch = Directory.CreateTempSubdirectory("wardrobe-style-read-");
        var snapshot = Path.Combine(scratch.FullName, "catalog.db");
        try
        {
            new WardrobeStore(database).CreateReadOnlySnapshot(snapshot);
            VerifySnapshot(snapshot);
            var copy = new WardrobeStore(snapshot); copy.Initialize();
            return copy.GetAll();
        }
        finally { scratch.Delete(recursive: true); }
    }

    private static bool Pending(StyleReviewEntry entry) => entry.Profile == GarmentStyleProfile.Unknown && string.IsNullOrWhiteSpace(entry.Evidence);
    private static string Status(ClothingItem? item, StyleReviewEntry entry)
    {
        if (Pending(entry)) return "Pending";
        if (item is null) return "Missing";
        if (StyleReviewFingerprint.For(item) == entry.ExpectedFingerprint) return "Ready";
        return item.StyleProfile == entry.Profile ? "AlreadyApplied (perfil igual; no confirma otros metadatos)" : "Stale";
    }
    private static void VerifySnapshot(string path)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open(); using var command = connection.CreateCommand(); command.CommandText = "PRAGMA quick_check";
        using var rows = command.ExecuteReader();
        if (!rows.Read() || !string.Equals(rows.GetString(0), "ok", StringComparison.Ordinal) || rows.Read()) throw new IOException("La copia SQLite no pasa la verificación de integridad.");
    }
    private static Dictionary<string, string?> ParseOptions(string[] args)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var index = 0; index < args.Length; index++)
        {
            var option = args[index];
            if (option is not ("--database" or "--output" or "--snapshot-output" or "--manifest" or "--backup-directory" or "--confirm") || result.ContainsKey(option)) throw new ArgumentException("Opción no válida o duplicada.");
            if (option == "--confirm") result.Add(option, null);
            else
            {
                if (++index == args.Length || args[index].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Falta el valor de " + option);
                result.Add(option, args[index]);
            }
        }
        return result;
    }
    private static string Required(Dictionary<string, string?> options, string key) => options.GetValueOrDefault(key) is { Length: > 0 } value ? value : throw new ArgumentException("Falta " + key);
}
