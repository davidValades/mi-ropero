namespace Wardrobe.Api.Storage;

public sealed class FileSystemBlobStore : IBlobStore
{
    private readonly string _root;
    private readonly string _rootWithSeparator;

    public FileSystemBlobStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        _root = Path.GetFullPath(root);
        _rootWithSeparator = _root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
    }

    public Task<bool> ExistsAsync(Guid ownerId, string sha256, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(File.Exists(ObjectPath(ownerId, sha256)));
    }

    public async Task PutIfAbsentAsync(Guid ownerId, string sha256, string contentType, Stream content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        var finalPath = ObjectPath(ownerId, sha256);
        Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);
        var temporaryPath = finalPath + "." + Guid.NewGuid().ToString("N") + ".partial";

        try
        {
            await using (var target = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await BlobHashing.CopyAndVerifyAsync(content, target, sha256, cancellationToken);

            if (File.Exists(finalPath)) return;
            try
            {
                File.Move(temporaryPath, finalPath, overwrite: false);
            }
            catch (IOException) when (File.Exists(finalPath))
            {
                // Another request published the identical immutable object first.
            }
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public Task<Stream?> OpenReadAsync(Guid ownerId, string sha256, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var objectPath = ObjectPath(ownerId, sha256);
        if (!File.Exists(objectPath))
            return Task.FromResult<Stream?>(null);

        Stream stream = new FileStream(objectPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<Stream?>(stream);
    }

    private string ObjectPath(Guid ownerId, string sha256)
    {
        BlobHashing.ValidateSha256(sha256);
        var ownerDirectory = Path.GetFullPath(Path.Combine(_root, ownerId.ToString("N")));
        if (!ownerDirectory.StartsWith(_rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La ruta del objeto queda fuera del almacenamiento configurado.");
        return Path.Combine(ownerDirectory, sha256.ToLowerInvariant());
    }
}
