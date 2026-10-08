using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Wardrobe.Persistence.Photos;

public enum StudioApprovalStatus { LegacyApproved, Pending, Approved, Changed, Unavailable }
public sealed record StudioApprovalSnapshot(StudioApprovalStatus Status, string? Sha256);
public sealed record StudioApprovalLease(long Generation, StudioApprovalSnapshot Previous);

/// <summary>Local, byte-bound consent. Missing legacy ledger is distinct from an unreadable ledger.</summary>
public sealed class StudioApprovalStore
{
    private readonly string _root;
    private readonly string _ledger;
    private readonly string _mutexName;

    public StudioApprovalStore(string photosRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(photosRoot);
        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(photosRoot));
        _ledger = Path.Combine(_root, "studio-approvals.json");
        var key = OperatingSystem.IsWindows() ? _root.ToUpperInvariant() : _root;
        _mutexName = "WardrobeStudioApproval-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    }

    // Recursive named mutex also lets publication hold the same exclusion across file movement and approval.
    // Never hold it across await, UI, network, or catalog interaction.
    public T ExecuteExclusive<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, _mutexName);
        var held = false;
        try
        {
            try { held = mutex.WaitOne(TimeSpan.FromSeconds(2)); }
            catch (AbandonedMutexException) { held = true; }
            if (!held) throw new IOException("Las fotos se están actualizando. Vuelve a intentarlo.");
            return action();
        }
        finally { if (held) mutex.ReleaseMutex(); }
    }

    public StudioApprovalStatus GetStatus(string relativePath, string studioSha256)
    {
        try
        {
            return ExecuteExclusive(() =>
            {
                var key = ValidateRelativePath(relativePath);
                ValidateHash(studioSha256);
                var data = Read();
                if (!data.Entries.TryGetValue(key, out var entry)) return LegacyStatus(key);
                if (entry.Status == StudioApprovalStatus.Approved)
                    return entry.Sha256!.Equals(studioSha256, StringComparison.OrdinalIgnoreCase)
                        ? StudioApprovalStatus.Approved : StudioApprovalStatus.Changed;
                return entry.Status == StudioApprovalStatus.LegacyApproved ? LegacyStatus(key) : entry.Status;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return StudioApprovalStatus.Unavailable; }
    }

    public StudioApprovalLease MarkPending(string relativePath) => ExecuteExclusive(() =>
    {
        var key = ValidateRelativePath(relativePath);
        var data = Read();
        data.Entries.TryGetValue(key, out var old);
        var previous = old is null ? new StudioApprovalSnapshot(LegacyStatus(key), null)
            : new StudioApprovalSnapshot(old.Status, old.Sha256);
        var generation = checked((old?.Generation ?? 0) + 1);
        data.Entries[key] = new Entry(generation, StudioApprovalStatus.Pending, null);
        Write(data);
        return new StudioApprovalLease(generation, previous);
    });

    public bool TryApprove(string relativePath, long generation, string studioSha256) => ExecuteExclusive(() =>
    {
        var key = ValidateRelativePath(relativePath);
        ValidateHash(studioSha256);
        var data = Read();
        if (!data.Entries.TryGetValue(key, out var entry) || entry.Generation != generation || entry.Status != StudioApprovalStatus.Pending)
            return false;
        data.Entries[key] = new Entry(generation, StudioApprovalStatus.Approved, studioSha256.ToLowerInvariant());
        Write(data);
        return true;
    });

    public bool TryRestore(string relativePath, StudioApprovalLease lease) => ExecuteExclusive(() =>
    {
        var key = ValidateRelativePath(relativePath);
        var data = Read();
        if (!data.Entries.TryGetValue(key, out var entry) || entry.Generation != lease.Generation) return false;
        ValidateEntry(new Entry(lease.Generation, lease.Previous.Status, lease.Previous.Sha256));
        data.Entries[key] = new Entry(checked(entry.Generation + 1), lease.Previous.Status, lease.Previous.Sha256);
        Write(data);
        return true;
    });

    public bool OwnsLease(string relativePath, long generation) => ExecuteExclusive(() =>
    {
        var key = ValidateRelativePath(relativePath);
        return Read().Entries.TryGetValue(key, out var entry) && entry.Generation == generation;
    });

    public string ValidateRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) throw new IOException("Ruta de foto no válida.");
        var parts = relativePath.Replace('\\', '/').Split('/');
        if (parts.Length != 2 || parts.Any(part => string.IsNullOrWhiteSpace(part) || part is "." or ".." ||
            part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains(':')) ||
            Path.GetExtension(parts[1]).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".webp"))
            throw new IOException("La foto debe pertenecer a una prenda del catálogo local.");
        // Check both the source route and the studio route, even if only one exists.
        RejectLink(_root);
        var itemRoot = Path.Combine(_root, parts[0]);
        RejectLink(itemRoot);
        RejectLink(Path.Combine(itemRoot, parts[1]));
        RejectLink(Path.Combine(itemRoot, "studio"));
        RejectLink(Path.Combine(itemRoot, "studio", parts[1]));
        RejectLink(_ledger);
        RejectLink(Path.Combine(_root, "studio-review.md"));
        return string.Join('/', parts);
    }

    private static void RejectLink(string path)
    {
        if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("No se pueden aprobar fotografías a través de enlaces.");
    }

    private StudioApprovalStatus LegacyStatus(string key)
    {
        var path = Path.Combine(_root, "studio-review.md");
        if (!File.Exists(path)) return StudioApprovalStatus.LegacyApproved;
        foreach (var line in File.ReadLines(path))
        {
            var start = line.IndexOf('`');
            var end = start < 0 ? -1 : line.IndexOf('`', start + 1);
            if (start >= 0 && end > start && line[(start + 1)..end].Replace('\\', '/').Equals(key, StringComparison.OrdinalIgnoreCase))
                return StudioApprovalStatus.Pending;
        }
        return StudioApprovalStatus.LegacyApproved;
    }

    private Ledger Read()
    {
        if (!File.Exists(_ledger)) return new Ledger(1, new(StringComparer.OrdinalIgnoreCase));
        try
        {
            var data = JsonSerializer.Deserialize<Ledger>(File.ReadAllText(_ledger));
            if (data is null || data.Version != 1 || data.Entries is null) throw new IOException("Registro de aprobación no válido.");
            var entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, entry) in data.Entries)
            {
                var normalized = ValidateRelativePath(key);
                ValidateEntry(entry);
                if (!entries.TryAdd(normalized, entry)) throw new IOException("Registro de aprobación ambiguo.");
            }
            return data with { Entries = entries };
        }
        catch (JsonException ex) { throw new IOException("No se puede leer la revisión de las fotos. No se enviarán sin validar.", ex); }
    }

    private static void ValidateEntry(Entry entry)
    {
        if (entry is null || entry.Generation <= 0 || entry.Status is not (StudioApprovalStatus.Pending or StudioApprovalStatus.Approved or StudioApprovalStatus.LegacyApproved))
            throw new IOException("Registro de aprobación no válido.");
        if (entry.Status == StudioApprovalStatus.Approved) ValidateHash(entry.Sha256);
        else if (entry.Sha256 is not null) throw new IOException("Registro de aprobación no válido.");
    }

    private static void ValidateHash(string? hash)
    {
        if (hash is null || hash.Length != 64 || !hash.All(Uri.IsHexDigit)) throw new IOException("La huella de la foto no es válida.");
    }

    private void Write(Ledger data)
    {
        Directory.CreateDirectory(_root);
        var temp = _ledger + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, data);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, _ledger, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private sealed record Entry(long Generation, StudioApprovalStatus Status, string? Sha256);
    private sealed record Ledger(int Version, Dictionary<string, Entry> Entries);
}
