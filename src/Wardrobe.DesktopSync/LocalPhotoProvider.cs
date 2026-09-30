using System.Security.Cryptography;
using Wardrobe.Contracts;
using Wardrobe.Persistence.Sync;

namespace Wardrobe.DesktopSync;

public sealed record PreparedDesktopOperation(SyncOperation Operation, IReadOnlyList<DesktopMediaUpload> MediaUploads);

public sealed class LocalPhotoProvider
{
    private readonly string _photosRoot;
    private readonly string _photosRootWithSeparator;

    public LocalPhotoProvider(string photosRoot)
    {
        if (string.IsNullOrWhiteSpace(photosRoot))
            throw new ArgumentException("La raíz de fotografías es obligatoria.", nameof(photosRoot));

        _photosRoot = Path.GetFullPath(photosRoot);
        _photosRootWithSeparator = _photosRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }

    public async Task<PreparedDesktopOperation> PrepareAsync(PendingSyncOperation pending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        cancellationToken.ThrowIfCancellationRequested();
        if (pending.Operation.EntityKind != SyncEntityKind.Garment)
            return new PreparedDesktopOperation(pending.Operation, []);

        var snapshot = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(pending.Operation.PayloadJson);
        var retainedStreams = new Dictionary<string, MediaFile>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var photos = new List<PhotoSnapshot>();
            foreach (var photo in snapshot.Photos)
            {
                var original = await DescribeAsync(ResolveExisting(photo.RelativePath), cancellationToken);
                var studioPath = StudioPathFor(photo.RelativePath);
                var studio = File.Exists(studioPath)
                    ? await DescribeAsync(studioPath, cancellationToken)
                    : original;

                Retain(studio, retainedStreams);
                if (!ReferenceEquals(studio, original)) Retain(original, retainedStreams);

                photos.Add(photo with
                {
                    Sha256 = studio.Sha256,
                    Bytes = studio.Bytes,
                    ContentType = studio.ContentType,
                    SourceSha256 = original.Sha256,
                    SourceBytes = original.Bytes,
                    SourceContentType = original.ContentType
                });
            }

            var enriched = pending.Operation with
            {
                PayloadJson = CatalogSnapshotMapper.Serialize(snapshot with { Photos = photos })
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

    private string ResolveExisting(string relativePath)
    {
        var path = Resolve(relativePath);
        if (!File.Exists(path))
            throw new IOException($"Falta la foto local '{CatalogSnapshotMapper.NormalizeRelativePath(relativePath)}'.");
        return path;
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
