using System.Security.Cryptography;
using Wardrobe.Api.Storage;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class BlobStoreTests
{
    [Fact]
    public async Task FileSystemBlobStoreRejectsIncorrectClaimedHashWithoutPublishingBytes()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-blob-test-");
        try
        {
            var store = new FileSystemBlobStore(root.FullName);
            await using var bytes = new MemoryStream("not-the-claimed-content"u8.ToArray());

            await Assert.ThrowsAsync<InvalidDataException>(() =>
                store.PutIfAbsentAsync(Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"), new string('0', 64), "image/jpeg", bytes, CancellationToken.None));

            Assert.Empty(Directory.EnumerateFiles(root.FullName, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(root.FullName, recursive: true);
        }
    }

    [Fact]
    public async Task FileSystemBlobStorePublishesMatchingBytesOnlyOnce()
    {
        var root = Directory.CreateTempSubdirectory("wardrobe-blob-test-");
        try
        {
            var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            var content = "studio-photo"u8.ToArray();
            var sha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
            var store = new FileSystemBlobStore(root.FullName);

            await using (var first = new MemoryStream(content))
                await store.PutIfAbsentAsync(ownerId, sha256, "image/jpeg", first, CancellationToken.None);
            await using (var retry = new MemoryStream(content))
                await store.PutIfAbsentAsync(ownerId, sha256, "image/jpeg", retry, CancellationToken.None);

            Assert.True(await store.ExistsAsync(ownerId, sha256, CancellationToken.None));
            Assert.Single(Directory.EnumerateFiles(root.FullName, "*", SearchOption.AllDirectories));
        }
        finally
        {
            Directory.Delete(root.FullName, recursive: true);
        }
    }
}
