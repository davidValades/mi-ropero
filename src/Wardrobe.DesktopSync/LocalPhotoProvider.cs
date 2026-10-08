using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Contracts;
using Wardrobe.Persistence.Sync;
using Wardrobe.Persistence.Photos;

namespace Wardrobe.DesktopSync;

public sealed record PreparedDesktopOperation(SyncOperation Operation, IReadOnlyList<DesktopMediaUpload> MediaUploads);

public sealed class LocalPhotoProvider
{
    private readonly string _photosRoot;
    private readonly string _photosRootWithSeparator;
    private readonly StudioApprovalStore _approvals;

    public LocalPhotoProvider(string photosRoot)
    {
        if (string.IsNullOrWhiteSpace(photosRoot))
            throw new ArgumentException("La raíz de fotografías es obligatoria.", nameof(photosRoot));

        _photosRoot = Path.GetFullPath(photosRoot);
        _approvals = new StudioApprovalStore(_photosRoot);
        _photosRootWithSeparator = _photosRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }

    public async Task<PreparedDesktopOperation> PrepareAsync(PendingSyncOperation pending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        cancellationToken.ThrowIfCancellationRequested();
        if (pending.Operation.EntityKind != SyncEntityKind.Garment || pending.Operation.Kind == SyncOperationKind.SetLaundryAvailability)
            return new PreparedDesktopOperation(pending.Operation, []);

        var snapshot = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(pending.Operation.PayloadJson);
        var retainedStreams = new Dictionary<string, MediaFile>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var photos = new List<PhotoSnapshot>();
            foreach (var photo in snapshot.Photos)
            {
                var normalized = _approvals.ValidateRelativePath(photo.RelativePath);
                if (!normalized.Split('/')[0].Equals(snapshot.Id, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("La fotografía no pertenece a la prenda que se está sincronizando.");
                var studioPath = StudioPathFor(photo.RelativePath);
                if (!File.Exists(studioPath))
                    throw new IOException($"Falta la foto de estudio '{photo.RelativePath}'. No se enviará la original; prepara la versión retocada antes de sincronizar.");
                var studio = await DescribeAsync(studioPath, cancellationToken);

                Retain(studio, retainedStreams);
                var approval = _approvals.GetStatus(photo.RelativePath, studio.Sha256);
                if (approval is not (StudioApprovalStatus.Approved or StudioApprovalStatus.LegacyApproved))
                    throw new DesktopPhotoReviewRequiredException(photo.RelativePath, approval);

                photos.Add(photo with
                {
                    Sha256 = studio.Sha256,
                    Bytes = studio.Bytes,
                    ContentType = studio.ContentType,
                    SourceSha256 = null,
                    SourceBytes = null,
                    SourceContentType = null
                });
            }

            var payload = CatalogSnapshotMapper.Serialize(snapshot with { Photos = photos });
            using var original = JsonDocument.Parse(pending.Operation.PayloadJson);
            if (!original.RootElement.EnumerateObject().Any(property =>
                property.Name.Equals("styleProfile", StringComparison.OrdinalIgnoreCase)))
            {
                // Old queued changes did not carry a style. Do not turn omission into an explicit reset.
                var json = JsonNode.Parse(payload)!.AsObject();
                json.Remove("styleProfile");
                payload = json.ToJsonString();
            }
            var enriched = pending.Operation with
            {
                PayloadJson = payload
            };
            var uploads = retainedStreams.Values
                .OrderBy(file => file.Sha256, StringComparer.Ordinal)
                .Select(file => new DesktopMediaUpload(file.Sha256, file.ContentType, file.Content))
                .ToArray();
            return new PreparedDesktopOperation(enriched, uploads);
        }
        catch
        {
            foreach (var media in retainedStreams.Values) await media.Content.DisposeAsync();
            throw;
        }
    }

    private void Retain(MediaFile media, IDictionary<string, MediaFile> retainedStreams)
    {
        if (retainedStreams.TryAdd(media.Sha256, media)) return;
        if (media.Content is not null) media.Content.Dispose();
    }

    private string StudioPathFor(string relativePath)
    {
        var original = Resolve(relativePath);
        return Path.Combine(Path.GetDirectoryName(original)!, "studio", Path.GetFileName(original));
    }

    private string Resolve(string relativePath)
    {
        var normalized = CatalogSnapshotMapper.NormalizeRelativePath(relativePath);
        var fullPath = Path.GetFullPath(Path.Combine(_photosRoot, normalized.Replace('/', Path.DirectorySeparatorChar)));
        if (!fullPath.StartsWith(_photosRootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new IOException("La ruta de una fotografía queda fuera del catálogo local.");
        return fullPath;
    }

    private static async Task<MediaFile> DescribeAsync(string path, CancellationToken cancellationToken)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        try
        {
            var hash = await SHA256.HashDataAsync(stream, cancellationToken);
            stream.Position = 0;
            var contentType = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                _ => throw new IOException("El formato de la fotografía local no está permitido para sincronizar.")
            };
            return new MediaFile(Convert.ToHexString(hash).ToLowerInvariant(), stream.Length, contentType, stream);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    private sealed record MediaFile(string Sha256, long Bytes, string ContentType, Stream Content);
}
