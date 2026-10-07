namespace Wardrobe.Persistence.Today;
public sealed class LocalWeatherProfileStore(string dataRoot)
{
    public Guid Read()
    {
        var root = Path.GetFullPath(dataRoot); var path = Path.Combine(root, "local-weather-profile.json");
        var key = OperatingSystem.IsWindows() ? root.ToUpperInvariant() : root;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)));
        using var mutex = new Mutex(false, "WardrobeWeatherIdentity-" + hash); var held = false;
        try
        {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(2)); } catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("La identidad local se está guardando.");
            Photos.PrimaryPhotoPreferencesStore.RejectLinks(path);
            if (File.Exists(path))
            {
                try
                {
                    var value = System.Text.Json.JsonSerializer.Deserialize<Guid>(File.ReadAllText(path));
                    if (value != Guid.Empty) return value;
                }
                catch (System.Text.Json.JsonException ex) { throw new IOException("La identidad local no es válida.", ex); }
                throw new IOException("La identidad local no es válida.");
            }
            Directory.CreateDirectory(root); var id = Guid.NewGuid(); var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { System.Text.Json.JsonSerializer.Serialize(stream, id); stream.Flush(true); }
                File.Move(temp, path, false); return id;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        finally { if (held) mutex.ReleaseMutex(); }
    }
}
