using Wardrobe.Contracts;
using Wardrobe.DesktopSync;

namespace Wardrobe.Domain.Tests.Fakes;

internal sealed class RecordingMigrationCloudClient : ICloudWardrobeClient
{
    private readonly List<SyncChange> _changes = [];

    public List<string> Calls { get; } = [];
    public int? FailPushCallOnce { get; set; }
    private int _pushCalls;
    public List<Guid> AcceptedOperationIds { get; } = [];

    public Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add("media");
        // HttpRequestMessage disposes its StreamContent after a real upload.
        upload.Content.Dispose();
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add("push");
        if (++_pushCalls == FailPushCallOnce) throw new HttpRequestException("Interrupción de lote");
        var receipts = new List<SyncOperationReceipt>();
        foreach (var operation in request.Operations)
        {
            AcceptedOperationIds.Add(operation.OperationId);
            var revision = _changes.Count + 1L;
            _changes.Add(new SyncChange(
                revision,
                operation.EntityKind,
                operation.EntityId,
                operation.Kind,
                revision,
                DateTimeOffset.UtcNow,
                operation.PayloadJson));
            receipts.Add(new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Applied, revision, null));
        }

        return Task.FromResult<IReadOnlyList<SyncOperationReceipt>>(receipts);
    }

    public Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add("pull");
        var changes = _changes.Where(change => change.ServerRevision > afterRevision).ToArray();
        return Task.FromResult(new SyncPullResponse(changes.Length == 0 ? afterRevision : changes[^1].ServerRevision, changes));
    }
}
