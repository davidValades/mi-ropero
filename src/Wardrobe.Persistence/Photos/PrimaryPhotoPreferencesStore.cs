using Wardrobe.Domain;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Wardrobe.Persistence.Photos;

public sealed class PrimaryPhotoPreferencesStore(string dataRoot)
{
    private readonly string _root = Path.GetFullPath(dataRoot);
    public event Action<string>? Changed;
    public string? ReadNotice { get; private set; }
    private string FilePath => Path.Combine(_root, "primary-photo-preferences.json");

    public PrimaryPhotoChoice? Read(string itemId)
    {
        try { var result = Exclusive(() => Load().GetValueOrDefault(itemId)); ReadNotice = null; return result; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { ReadNotice = "No se pudo leer la foto principal. Se muestra una alternativa disponible."; return null; }
    }

    public void Save(string itemId, PrimaryPhotoChoice choice)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var normalized = ValidateChoice(itemId, choice);
        Exclusive(() => { var data = Load(); data[itemId] = normalized; Write(data); return true; });
        Changed?.Invoke(itemId);
    }

    public void Reset(string itemId)
    {
        ValidateOwner(itemId);
        Exclusive(() => { var data = Load(); data.Remove(itemId); Write(data); return true; });
        Changed?.Invoke(itemId);
    }

    internal static PrimaryPhotoChoice ValidateChoice(string itemId, PrimaryPhotoChoice choice)
    {
        ValidateOwner(itemId);
        if (!Enum.IsDefined(choice.Variant)) throw new IOException("Variante de foto no válida.");
        var parts = (choice.RelativePath ?? "").Replace('\\', '/').Split('/');
        if (parts.Length != 2 || !parts[0].Equals(itemId, StringComparison.OrdinalIgnoreCase) ||
            parts[1] is "." or ".." || string.IsNullOrWhiteSpace(parts[1]) ||
            parts[1].IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || parts[1].Contains(':') ||
            Path.GetExtension(parts[1]).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".webp"))
            throw new IOException("La foto no pertenece a esta prenda.");
        return choice with { RelativePath = itemId + "/" + parts[1] };
    }

    private static void ValidateOwner(string itemId)
    {
        if (string.IsNullOrWhiteSpace(itemId) || itemId is "." or ".." || itemId.Contains('/') || itemId.Contains('\\') ||
            itemId.Contains(':') || itemId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new IOException("Prenda no válida.");
    }

    internal static void RejectLinks(string path)
    {
        // Check ancestors too: a safe final directory can be reached through an unsafe parent.
        for (var current = Path.GetFullPath(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            try { if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException("La foto no puede utilizar enlaces."); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    private T Exclusive<T>(Func<T> action)
    {
        var key = OperatingSystem.IsWindows() ? _root.ToUpperInvariant() : _root;
        using var mutex = new Mutex(false, "WardrobePrimaryPhoto-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))));
        var held = false;
        try
        {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(2)); } catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("La foto principal se está guardando. Vuelve a intentarlo.");
            RejectLinks(FilePath);
            return action();
        }
        finally { if (held) mutex.ReleaseMutex(); }
    }

    private Dictionary<string, PrimaryPhotoChoice> Load()
    {
        if (!File.Exists(FilePath)) return new(StringComparer.OrdinalIgnoreCase);
        try
        {
            var ledger = JsonSerializer.Deserialize<Ledger>(File.ReadAllText(FilePath));
            if (ledger is null || ledger.Version != 1 || ledger.Choices is null) throw new IOException("Preferencias de foto no válidas.");
            var data = new Dictionary<string, PrimaryPhotoChoice>(StringComparer.OrdinalIgnoreCase);
            foreach (var (id, choice) in ledger.Choices)
            {
                if (choice is null || !data.TryAdd(id, ValidateChoice(id, choice))) throw new IOException("Preferencia de foto ambigua.");
            }
            return data;
        }
        catch (JsonException ex) { throw new IOException("No se pueden leer las preferencias de foto.", ex); }
    }

    private void Write(Dictionary<string, PrimaryPhotoChoice> choices)
    {
        Directory.CreateDirectory(_root);
        var temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { JsonSerializer.Serialize(stream, new Ledger(1, choices)); stream.Flush(true); }
            RejectLinks(FilePath);
            File.Move(temp, FilePath, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    private sealed record Ledger(int Version, Dictionary<string, PrimaryPhotoChoice> Choices);
}
