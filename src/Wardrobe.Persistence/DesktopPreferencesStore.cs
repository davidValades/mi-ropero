using Wardrobe.Domain;
using Wardrobe.Persistence.Photos;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
namespace Wardrobe.Persistence;
public sealed record DesktopPreferences(OutfitOccasion Occasion, PaletteIntent Palette);
public sealed class DesktopPreferencesStore(string root)
{
    private readonly string _root = Path.GetFullPath(root);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DesktopPreferences Defaults = new(OutfitOccasion.Daily, PaletteIntent.Balanced);
    private string FilePath => Path.Combine(_root, "desktop-preferences.json");
    public event Action? Changed;
    public string? ReadNotice { get; private set; }
    public bool HasSavedPreferences { get; private set; }
    public DesktopPreferences Read()
    {
        try
        {
            var result = Exclusive(() =>
            {
                if (!File.Exists(FilePath)) { HasSavedPreferences = false; return Defaults; }
                var value = JsonSerializer.Deserialize<DesktopPreferences>(File.ReadAllText(FilePath), Json);
                if (value is null || !Enum.IsDefined(value.Occasion) || !Enum.IsDefined(value.Palette)) throw new InvalidDataException("Preferencia no válida.");
                HasSavedPreferences = true; return value;
            });
            ReadNotice = null; return result;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        { HasSavedPreferences = false; ReadNotice = "No se pudieron leer las preferencias. Se usan Diario y Fácil; el archivo se conserva."; return Defaults; }
    }
    public void Save(DesktopPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        if (!Enum.IsDefined(preferences.Occasion) || !Enum.IsDefined(preferences.Palette)) throw new ArgumentOutOfRangeException(nameof(preferences));
        Exclusive(() =>
        {
            Directory.CreateDirectory(_root); var temp = Path.Combine(_root, ".desktop-preferences-" + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { JsonSerializer.Serialize(stream, preferences, Json); stream.Flush(true); }
                File.Move(temp, FilePath, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return true;
        });
        HasSavedPreferences = true; ReadNotice = null; Changed?.Invoke();
    }
    public void Reset() => Save(Defaults);
    private T Exclusive<T>(Func<T> action)
    {
        var key = OperatingSystem.IsWindows() ? _root.ToUpperInvariant() : _root;
        using var mutex = new Mutex(false, "WardrobeDesktopPreferences-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))));
        var held = false;
        try
        {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(2)); } catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("Las preferencias están siendo guardadas en otra ventana.");
            PrimaryPhotoPreferencesStore.RejectLinks(FilePath); return action();
        }
        finally { if (held) mutex.ReleaseMutex(); }
    }
}
