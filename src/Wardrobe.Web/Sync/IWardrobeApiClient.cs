using Wardrobe.Contracts;

namespace Wardrobe.Web.Sync;

public interface IWardrobeApiClient
{
    Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken cancellationToken);
    Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken cancellationToken);
}

public sealed class SyncApiException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
