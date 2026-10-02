using System.Security.Cryptography;
using Wardrobe.Contracts;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.DesktopSync;

public sealed class InitialMigrationService
{
    private readonly WardrobeStore _store;
    private readonly string _photosRoot;
    private readonly string _backupRoot;
    private readonly DesktopSyncCoordinator _coordinator;
    private readonly ICloudWardrobeClient _cloud;
    private readonly TimeProvider _timeProvider;

    public InitialMigrationService(
        WardrobeStore store,
        string photosRoot,
        string backupRoot,
        DesktopSyncCoordinator coordinator,
        ICloudWardrobeClient cloud,
        TimeProvider timeProvider)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _photosRoot = string.IsNullOrWhiteSpace(photosRoot)
            ? throw new ArgumentException("La raíz de fotografías es obligatoria.", nameof(photosRoot))
            : photosRoot;
        _backupRoot = string.IsNullOrWhiteSpace(backupRoot)
            ? throw new ArgumentException("La carpeta de copias es obligatoria.", nameof(backupRoot))
            : backupRoot;
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
        _cloud = cloud ?? throw new ArgumentNullException(nameof(cloud));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    }

    public async Task<MigrationReport> PrepareAsync(CancellationToken cancellationToken)
    {
        var preflight = await PrepareDetailsAsync(cancellationToken);
        return new MigrationReport(string.Empty, preflight.Garments.Count, preflight.Photos.Count,
            _store.GetPendingSyncOperations().Count, false);
    }

    public async Task<MigrationReport> MigrateAsync(IProgress<MigrationProgress>? progress, CancellationToken cancellationToken)
    {
        var preflight = await PrepareDetailsAsync(cancellationToken);
        progress?.Report(new MigrationProgress("Fotos verificadas", preflight.Photos.Count, preflight.Photos.Count, preflight.TotalBytes));

        cancellationToken.ThrowIfCancellationRequested();
        var backup = _store.GetInitialMigrationBackupPath();
        if (backup is null)
        {
            progress?.Report(new MigrationProgress("Creando copia local", 0, 1, 0));
            backup = await Task.Run(() => WardrobeBackup.Create(_store, _photosRoot, _backupRoot), cancellationToken);
        }
        else if (!File.Exists(backup))
            throw new IOException("No se encuentra la copia de seguridad de la migración. Revisa su ubicación antes de continuar.");
        progress?.Report(new MigrationProgress("Copia local creada", 1, 1, preflight.TotalBytes));

        await _store.EnqueueCompleteLocalSnapshotAsync(cancellationToken, backup);
        progress?.Report(new MigrationProgress("Catálogo preparado", preflight.Garments.Count, preflight.Garments.Count, preflight.TotalBytes));

        var sync = await _coordinator.SynchronizeAsync(cancellationToken, progress);
        if (sync.RecoverableErrors.Count > 0)
            throw new InvalidOperationException("La migración no pudo completar todos los cambios; la copia local se conserva intacta.");

        var verified = await VerifyRemoteSnapshotAsync(preflight, cancellationToken);
        if (!verified)
        {
            // A legacy migration may have uploaded originals or older studio outputs.
            // Reusing those accepted IDs cannot correct them. Reconcile once with fresh
            // garment operations after pulling the latest metadata; never replay outfits.
            progress?.Report(new MigrationProgress("Actualizando fotos de estudio anteriores", 0, preflight.Garments.Count, 0));
            await _store.EnqueueGarmentMediaRepairAsync(cancellationToken);
            sync = await _coordinator.SynchronizeAsync(cancellationToken, progress);
            if (sync.RecoverableErrors.Count > 0)
                throw new InvalidOperationException("No se pudieron actualizar todas las fotos de estudio; los cambios siguen pendientes y la copia local se conserva intacta.");
            verified = await VerifyRemoteSnapshotAsync(preflight, cancellationToken);
        }
        if (!verified)
            throw new InvalidOperationException("La migración no pudo verificarse; la copia local se conserva intacta.");

        await _store.MarkMigrationCompletedAsync(_timeProvider.GetUtcNow(), cancellationToken);
        progress?.Report(new MigrationProgress("Migración verificada", preflight.Garments.Count, preflight.Garments.Count, preflight.TotalBytes));
        return new MigrationReport(backup, preflight.Garments.Count, preflight.Photos.Count, sync.PendingCount, true);
    }

    private async Task<MigrationPreflight> PrepareDetailsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pairs = WardrobeBackup.EnumeratePhotoPairs(_store, _photosRoot, requireOriginalAndStudio: false);
        var photos = new List<MigrationPhoto>();
        foreach (var pair in pairs)
        {
            if (!File.Exists(pair.StudioPath))
                throw new IOException($"Falta la foto de estudio '{pair.RelativePath}'. No se enviará la original; prepara la versión retocada antes de migrar.");
            var studio = await DescribeAsync(pair.StudioPath, cancellationToken);
            photos.Add(new MigrationPhoto(pair.ItemId, pair.RelativePath, studio.Sha256, studio.Bytes));
        }

        var garments = _store.GetAll(includeDeleted: true)
            .Select(item => new MigrationGarment(item.Id, _store.GetById(item.Id) is null))
            .ToArray();
        return new MigrationPreflight(garments, photos, photos.Sum(photo => photo.Bytes));
    }

    private async Task<bool> VerifyRemoteSnapshotAsync(MigrationPreflight preflight, CancellationToken cancellationToken)
    {
        var remote = await _cloud.PullAsync(0, cancellationToken);
        var garments = new Dictionary<string, GarmentSnapshot>(StringComparer.Ordinal);
        foreach (var change in remote.Changes.OrderBy(change => change.ServerRevision))
        {
            if (change.EntityKind != SyncEntityKind.Garment) continue;
            var snapshot = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(change.PayloadJson);
            if (!string.Equals(change.EntityId, snapshot.Id, StringComparison.Ordinal)) return false;
            garments[snapshot.Id] = snapshot with { IsDeleted = change.Kind == SyncOperationKind.Delete || snapshot.IsDeleted };
        }

        if (garments.Count != preflight.Garments.Count) return false;
        foreach (var expected in preflight.Garments)
        {
            if (!garments.TryGetValue(expected.Id, out var actual) || actual.IsDeleted != expected.IsDeleted)
                return false;
        }

        foreach (var expected in preflight.Photos)
        {
            if (!garments.TryGetValue(expected.ItemId, out var garment)) return false;
            var photo = garment.Photos.SingleOrDefault(candidate =>
                string.Equals(candidate.RelativePath, expected.RelativePath, StringComparison.Ordinal));
            if (photo is null || !string.Equals(photo.Sha256, expected.StudioSha256, StringComparison.OrdinalIgnoreCase) ||
                photo.SourceSha256 is not null || photo.SourceBytes is not null || photo.SourceContentType is not null)
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<MediaDigest> DescribeAsync(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return new MediaDigest(Convert.ToHexString(hash).ToLowerInvariant(), stream.Length);
    }

    private sealed record MigrationPreflight(
        IReadOnlyList<MigrationGarment> Garments,
        IReadOnlyList<MigrationPhoto> Photos,
        long TotalBytes);

    private sealed record MigrationGarment(string Id, bool IsDeleted);

    private sealed record MigrationPhoto(string ItemId, string RelativePath, string StudioSha256, long Bytes);

    private sealed record MediaDigest(string Sha256, long Bytes);
}
