using System.Security.Cryptography;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Tests.Fakes;

public sealed class InMemoryBlobStore : IBlobStore
{
    private readonly Dictionary<(Guid OwnerId, string Sha256), byte[]> _objects = [];

    public Task<bool> ExistsAsync(Guid ownerId, string sha256, CancellationToken cancellationToken) =>
        Task.FromResult(_objects.ContainsKey((ownerId, sha256.ToLowerInvariant())));

    public async Task PutIfAbsentAsync(Guid ownerId, string sha256, string contentType, Stream content, CancellationToken cancellationToken)
    {
        await using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        var bytes = copy.ToArray();
        var actual = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("El contenido no coincide con el checksum SHA-256 declarado.");

        _objects.TryAdd((ownerId, actual), bytes);
    }

    public Task<Stream?> OpenReadAsync(Guid ownerId, string sha256, CancellationToken cancellationToken)
    {
        if (_objects.TryGetValue((ownerId, sha256.ToLowerInvariant()), out var bytes))
            return Task.FromResult<Stream?>(new MemoryStream(bytes, writable: false));

        return Task.FromResult<Stream?>(null);
    }

    public void Add(Guid ownerId, string sha256, byte[] bytes) =>
        _objects[(ownerId, sha256.ToLowerInvariant())] = bytes;

    public void Clear() => _objects.Clear();
}
