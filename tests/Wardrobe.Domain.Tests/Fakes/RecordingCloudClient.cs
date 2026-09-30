using Wardrobe.Contracts;
using Wardrobe.DesktopSync;

namespace Wardrobe.Domain.Tests.Fakes;

internal sealed class RecordingCloudClient : ICloudWardrobeClient
{
    public List<string> Calls { get; } = [];
    public List<SyncOperation> PushedOperations { get; } = [];

    public Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add("media:W901/front.jpg");
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var operation in request.Operations)
        {
            Calls.Add("push:" + operation.EntityId);
            PushedOperations.Add(operation);
        }

        IReadOnlyList<SyncOperationReceipt> receipts = request.Operations
            .Select((operation, index) => new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Applied, index + 1, null))
            .ToArray();
        return Task.FromResult(receipts);
    }

    public Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Calls.Add("pull");
        return Task.FromResult(new SyncPullResponse(afterRevision, []));
    }
}
