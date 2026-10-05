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
            var authoritative = current.Cursor == 0;
            // Rejections need an authoritative entity snapshot, including revisions already consumed.
            // If recovery fails no receipt is acknowledged, so the same idempotent operations can recover later.
            if (receipts.Any(r => r.Status == SyncApplyStatus.Rejected) || current.ChangeReviews.Any(r => r.RemotePayloadJson is null && !r.RemoteAbsenceConfirmed))
            { pull = await api.PullAsync(0, cancellationToken); authoritative = true; }
            if (authoritative) await local.ApplyAuthoritativeRemoteAsync(receipts, pull, cancellationToken);
            else await local.ApplyRemoteAsync(receipts, pull, cancellationToken);

            var saved = await local.ReadAsync(cancellationToken);
            return saved.Outbox.Count > 0 || saved.ChangeReviews.Count > 0
                ? SyncStatus.PendingChanges : SyncStatus.Synchronized;
        }
        catch (HttpRequestException)
        {
            return current.Outbox.Count == 0 && current.ChangeReviews.Count == 0 ? SyncStatus.Offline : SyncStatus.OfflineWithPendingChanges;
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
