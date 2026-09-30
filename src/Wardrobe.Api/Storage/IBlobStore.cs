using System.Security.Cryptography;

namespace Wardrobe.Api.Storage;

public interface IBlobStore
{
    Task<bool> ExistsAsync(Guid ownerId, string sha256, CancellationToken cancellationToken);
    Task PutIfAbsentAsync(Guid ownerId, string sha256, string contentType, Stream content, CancellationToken cancellationToken);
    Task<Stream?> OpenReadAsync(Guid ownerId, string sha256, CancellationToken cancellationToken);
}

internal static class BlobHashing
{
    public static void ValidateSha256(string sha256)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha256);
        if (sha256.Length != 64 || sha256.Any(character => !Uri.IsHexDigit(character)))
            throw new ArgumentException("El checksum SHA-256 debe contener 64 caracteres hexadecimales.", nameof(sha256));
    }

    public static async Task CopyAndVerifyAsync(Stream source, Stream destination, string expectedSha256, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        ValidateSha256(expectedSha256);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        while (true)
        {
            var read = await source.ReadAsync(buffer.AsMemory(), cancellationToken);
            if (read == 0) break;
            hash.AppendData(buffer, 0, read);
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        var actualSha256 = Convert.ToHexString(hash.GetHashAndReset());
        if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expectedSha256), Convert.FromHexString(actualSha256)))
            throw new InvalidDataException("El contenido no coincide con el checksum SHA-256 declarado.");
    }
}
