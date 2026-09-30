using System.Security.Cryptography;
using Wardrobe.Api.Storage;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class S3BlobStoreTests
{
    [Fact]
    public async Task S3BlobStoreUsesPrivateOwnerScopedWriteForNewObject()
    {
        var client = new RecordingS3ObjectClient();
        var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var content = "studio-photo"u8.ToArray();
        var sha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var store = new S3BlobStore(client, "wardrobe-private");
        await using var stream = new MemoryStream(content);

        await store.PutIfAbsentAsync(ownerId, sha256, "image/jpeg", stream, CancellationToken.None);

        var request = Assert.Single(client.Writes);
        Assert.Equal(S3ObjectAccess.Private, request.Access);
        Assert.Equal($"owners/{ownerId:N}/{sha256}", request.Key);
    }

    [Fact]
    public async Task S3BlobStoreDoesNotWriteWhenTheChecksumAlreadyExists()
    {
        var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var content = "studio-photo"u8.ToArray();
        var sha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        var client = new RecordingS3ObjectClient { ExistingKeys = [$"owners/{ownerId:N}/{sha256}"] };
        var store = new S3BlobStore(client, "wardrobe-private");
        await using var stream = new MemoryStream(content);

        await store.PutIfAbsentAsync(ownerId, sha256, "image/jpeg", stream, CancellationToken.None);

        Assert.Empty(client.Writes);
    }

    private sealed class RecordingS3ObjectClient : IS3ObjectClient
    {
        public HashSet<string> ExistingKeys { get; init; } = new(StringComparer.Ordinal);
        public List<S3PutRequest> Writes { get; } = [];

        public Task<bool> ExistsAsync(string bucket, string key, CancellationToken cancellationToken) =>
            Task.FromResult(ExistingKeys.Contains(key));

        public Task<bool> PutIfAbsentAsync(S3PutRequest request, CancellationToken cancellationToken)
        {
            Writes.Add(request);
            return Task.FromResult(true);
        }

        public Task<Stream?> OpenReadAsync(string bucket, string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(null);
    }
}
