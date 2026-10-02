using Wardrobe.Contracts;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.Sync;

public enum SyncStatus
{
    Synchronized,
    Offline,
    OfflineWithPendingChanges,
    AuthenticationRequired,
    Failed,
    PendingChanges
}

public sealed class WebSyncClient(IWardrobeApiClient api, ILocalWardrobeStore local)
{
    public async Task<SyncStatus> SynchronizeAsync(CancellationToken cancellationToken)
    {
        var current = await local.ReadAsync(cancellationToken);

        try
        {
            IReadOnlyList<SyncOperationReceipt> receipts = [];
            if (current.Outbox.Count > 0)
                receipts = await api.PushAsync(new SyncPushRequest(current.Outbox), cancellationToken);

            var pull = await api.PullAsync(current.Cursor, cancellationToken);
            await local.ApplyRemoteAsync(receipts, pull, cancellationToken);

            if (receipts.Any(receipt => receipt.Status == SyncApplyStatus.Rejected)) return SyncStatus.Failed;
            return (await local.ReadAsync(cancellationToken)).Outbox.Count > 0
                ? SyncStatus.PendingChanges : SyncStatus.Synchronized;
        }
        catch (HttpRequestException)
        {
            return current.Outbox.Count == 0 ? SyncStatus.Offline : SyncStatus.OfflineWithPendingChanges;
        }
        catch (SyncApiException error) when (IsAuthenticationFailure(error.Code))
        {
            return SyncStatus.AuthenticationRequired;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SyncApiException)
        {
            return SyncStatus.Failed;
        }
        catch (LocalStoreContentionException)
        {
            return SyncStatus.Failed;
        }
    }

    private static bool IsAuthenticationFailure(string code) =>
        string.Equals(code, "device_session_required", StringComparison.Ordinal) ||
        string.Equals(code, "security_request_rejected", StringComparison.Ordinal);
}
