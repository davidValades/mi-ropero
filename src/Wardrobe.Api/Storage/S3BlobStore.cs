using System.Net;
using Amazon.S3;
using Amazon.S3.Model;

namespace Wardrobe.Api.Storage;

public enum S3ObjectAccess
{
    Private,
    PublicRead
}

public sealed record S3PutRequest(
    string Bucket,
    string Key,
    string ContentType,
    Stream Content,
    S3ObjectAccess Access,
    bool OnlyIfAbsent);

public interface IS3ObjectClient
{
    Task<bool> ExistsAsync(string bucket, string key, CancellationToken cancellationToken);
    Task<bool> PutIfAbsentAsync(S3PutRequest request, CancellationToken cancellationToken);
    Task<Stream?> OpenReadAsync(string bucket, string key, CancellationToken cancellationToken);
}

public sealed class S3BlobStore : IBlobStore
{
    private readonly IS3ObjectClient _client;
    private readonly string _bucket;

    public S3BlobStore(IS3ObjectClient client, string bucket)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(bucket);
        _client = client;
        _bucket = bucket;
    }

    public Task<bool> ExistsAsync(Guid ownerId, string sha256, CancellationToken cancellationToken) =>
        _client.ExistsAsync(_bucket, ObjectKey(ownerId, sha256), cancellationToken);

    public async Task PutIfAbsentAsync(Guid ownerId, string sha256, string contentType, Stream content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        var key = ObjectKey(ownerId, sha256);
        var temporaryPath = Path.Combine(Path.GetTempPath(), "mi-ropero-s3-" + Guid.NewGuid().ToString("N") + ".partial");
        try
        {
            await using (var temporary = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                await BlobHashing.CopyAndVerifyAsync(content, temporary, sha256, cancellationToken);

            if (await _client.ExistsAsync(_bucket, key, cancellationToken)) return;
            await using var upload = new FileStream(temporaryPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            await _client.PutIfAbsentAsync(new S3PutRequest(_bucket, key, contentType, upload, S3ObjectAccess.Private, OnlyIfAbsent: true), cancellationToken);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public Task<Stream?> OpenReadAsync(Guid ownerId, string sha256, CancellationToken cancellationToken) =>
        _client.OpenReadAsync(_bucket, ObjectKey(ownerId, sha256), cancellationToken);

    private static string ObjectKey(Guid ownerId, string sha256)
    {
        BlobHashing.ValidateSha256(sha256);
        return $"owners/{ownerId:N}/{sha256.ToLowerInvariant()}";
    }
}

public sealed class AwsS3ObjectClient(IAmazonS3 client) : IS3ObjectClient
{
    public async Task<bool> ExistsAsync(string bucket, string key, CancellationToken cancellationToken)
    {
        try
        {
            await client.GetObjectMetadataAsync(new GetObjectMetadataRequest { BucketName = bucket, Key = key }, cancellationToken);
            return true;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
    }

    public async Task<bool> PutIfAbsentAsync(S3PutRequest request, CancellationToken cancellationToken)
    {
        var put = new PutObjectRequest
        {
            BucketName = request.Bucket,
            Key = request.Key,
            ContentType = request.ContentType,
            InputStream = request.Content,
            IfNoneMatch = request.OnlyIfAbsent ? "*" : null
        };
        if (request.Access == S3ObjectAccess.PublicRead) put.CannedACL = S3CannedACL.PublicRead;

        try
        {
            await client.PutObjectAsync(put, cancellationToken);
            return true;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            return false;
        }
    }

    public async Task<Stream?> OpenReadAsync(string bucket, string key, CancellationToken cancellationToken)
    {
        try
        {
            var response = await client.GetObjectAsync(new GetObjectRequest { BucketName = bucket, Key = key }, cancellationToken);
            return new S3ResponseStream(response.ResponseStream, response);
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    private sealed class S3ResponseStream(Stream inner, GetObjectResponse response) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(ReadOnlySpan<byte> buffer) => throw new NotSupportedException();
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => throw new NotSupportedException();
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
                response.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await inner.DisposeAsync();
            response.Dispose();
            await base.DisposeAsync();
        }
    }
}
