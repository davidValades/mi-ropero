using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Endpoints;

public static class MediaEndpoints
{
    private const long MaximumMediaBytes = 25 * 1024 * 1024;
    private static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg",
        "image/png",
        "image/webp"
    };

    public static void MapMediaEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/media");
        group.MapPut("/{sha256}", UploadAsync).RequireDeviceSession();
        group.MapGet("/{sha256}", DownloadAsync).RequireDeviceSession();
    }

    private static async Task<IResult> UploadAsync(
        string sha256,
        HttpContext context,
        WardrobeDbContext db,
        IBlobStore blobs,
        CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength is > MaximumMediaBytes)
            return ApiResults.BadRequest("media_too_large", "La foto supera el tamaño máximo permitido.");

        BlobHashing.ValidateSha256(sha256);
        var contentType = context.Request.ContentType?.Split(';', 2)[0].Trim();
        if (string.IsNullOrWhiteSpace(contentType) || !AllowedContentTypes.Contains(contentType))
            return ApiResults.BadRequest("invalid_media_type", "El formato de imagen no está permitido.");

        var principal = context.GetDevicePrincipal();
        var source = new CountingReadStream(context.Request.Body, MaximumMediaBytes);
        await blobs.PutIfAbsentAsync(principal.OwnerId, sha256, contentType, source, cancellationToken);

        var normalizedSha256 = sha256.ToLowerInvariant();
        var media = await db.MediaObjects.FindAsync([principal.OwnerId, normalizedSha256], cancellationToken);
        if (media is null)
        {
            db.MediaObjects.Add(new MediaObjectEntity
            {
                OwnerId = principal.OwnerId,
                Sha256 = normalizedSha256,
                ContentType = contentType,
                Bytes = source.BytesRead,
                CreatedAtUtc = DateTimeOffset.UtcNow
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> DownloadAsync(
        string sha256,
        HttpContext context,
        WardrobeDbContext db,
        IBlobStore blobs,
        CancellationToken cancellationToken)
    {
        BlobHashing.ValidateSha256(sha256);
        var principal = context.GetDevicePrincipal();
        var normalizedSha256 = sha256.ToLowerInvariant();
        var media = await db.MediaObjects.SingleOrDefaultAsync(
            candidate => candidate.OwnerId == principal.OwnerId && candidate.Sha256 == normalizedSha256,
            cancellationToken);
        if (media is null)
            return ApiResults.NotFound("media_not_found", "La foto no está disponible en este armario.");

        var stream = await blobs.OpenReadAsync(principal.OwnerId, normalizedSha256, cancellationToken);
        return stream is null
            ? ApiResults.NotFound("media_not_found", "La foto no está disponible en este armario.")
            : Results.Stream(stream, media.ContentType, enableRangeProcessing: true);
    }

    private sealed class CountingReadStream(Stream inner, long maximumBytes) : Stream
    {
        public long BytesRead { get; private set; }

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override int Read(Span<byte> buffer) => Count(inner.Read(buffer));
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => Count(await inner.ReadAsync(buffer, offset, count, cancellationToken));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => Count(await inner.ReadAsync(buffer, cancellationToken));
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => throw new NotSupportedException();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        private int Count(int bytes)
        {
            BytesRead += bytes;
            if (BytesRead > maximumBytes)
                throw new InvalidDataException("La foto supera el tamaño máximo permitido.");
            return bytes;
        }
    }
}
