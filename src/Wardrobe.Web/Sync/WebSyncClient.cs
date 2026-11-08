using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using System.Text.Json;
using Microsoft.JSInterop;

namespace Wardrobe.Web.Sync;

public enum SyncStatus
{
    Synchronized,
    Offline,
    OfflineWithPendingChanges,
    AuthenticationRequired,
    Failed,
    PendingChanges,
    CompatibilityRequired
}

public sealed class WebSyncClient(IWardrobeApiClient api, ILocalWardrobeStore local)
{
    public async Task<SyncStatus> SynchronizeAsync(CancellationToken cancellationToken) => (await SynchronizeWithReceiptsAsync(cancellationToken)).Status;

    public async Task<WebSyncResult> SynchronizeWithReceiptsAsync(CancellationToken cancellationToken)
    {
        var current = await local.ReadAsync(cancellationToken);
        var stage = SyncStage.Capabilities;

        try
        {
            var brandCapabilities = await api.GetCapabilitiesAsync(cancellationToken);
            if (brandCapabilities.RecommendationProtocol >= 2 || current.RecommendationProtocol >= 2)
            {
                stage = SyncStage.ApplyLocal;
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    var before = await local.ReadAsync(cancellationToken);
                    if (before.DeviceId != current.DeviceId) return new(SyncStatus.AuthenticationRequired, []);
                    var next = before with { RecommendationProtocol = brandCapabilities.RecommendationProtocol,
                        SuperLikeProtocol = brandCapabilities.SuperLikeProtocol,
                        RecommendationCapabilityDeviceId = before.DeviceId };
                    if (await local.TrySaveSnapshotAsync(before, next, cancellationToken)) { current = next; break; }
                    if (attempt == 4) throw new LocalStoreContentionException();
                }
            }
            var refreshIntensity = brandCapabilities.SuperLikeProtocol >= 1 && !current.SuperLikeCatalogInitialized;
            if (brandCapabilities.RecommendationProtocol >= 1 && (!current.OutfitPreferencesInitialized || refreshIntensity))
            {
                stage = SyncStage.OutfitPreferences;
                var catalog = await api.GetOutfitPreferencesAsync(cancellationToken);
                stage = SyncStage.ApplyLocal;
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    var before = await local.ReadAsync(cancellationToken);
                    if (before.DeviceId != current.DeviceId) return new(SyncStatus.AuthenticationRequired, []);
                    var next = before.WithOutfitPreferenceCatalog(catalog, refreshIntensity);
                    if (await local.TrySaveSnapshotAsync(before, next, cancellationToken)) { current = next; break; }
                    if (attempt == 4) throw new LocalStoreContentionException();
                }
            }
            if (current.Outbox.Any(o => o.EntityKind == SyncEntityKind.Brand) && brandCapabilities.BrandCatalogProtocol < 1)
                return new(SyncStatus.CompatibilityRequired, []);
            if (brandCapabilities.BrandCatalogProtocol >= 1 && !current.BrandCatalogInitialized)
            {
                stage = SyncStage.BrandCatalog;
                var catalog = await api.GetBrandsAsync(cancellationToken);
                stage = SyncStage.ApplyLocal;
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    var before = await local.ReadAsync(cancellationToken);
                    if (before.DeviceId != current.DeviceId) return new(SyncStatus.AuthenticationRequired, []);
                    var withBrands = before.WithBrandCatalog(catalog);
                    if (await local.TrySaveSnapshotAsync(before, withBrands, cancellationToken)) { current = withBrands; break; }
                    if (attempt == 4) throw new LocalStoreContentionException();
                }
            }
            IReadOnlyList<SyncOperationReceipt> receipts = [];
            if (current.Outbox.Any(o => o.Kind is SyncOperationKind.WearWithLaundry or SyncOperationKind.SetLaundryAvailability or SyncOperationKind.UndoWear))
            {
                stage = SyncStage.Capabilities;
                var capabilities = await api.GetCapabilitiesAsync(cancellationToken);
                var hasLooks = current.Outbox.Any(o => o.Kind == SyncOperationKind.WearWithLaundry &&
                    JsonSerializer.Deserialize<WearWithLaundrySnapshot>(o.PayloadJson, JsonSerializerOptions.Web)?.Look is not null);
                var hasSelectiveLaundry = current.Outbox.Any(o => o.Kind == SyncOperationKind.WearWithLaundry &&
                    JsonSerializer.Deserialize<WearWithLaundrySnapshot>(o.PayloadJson, JsonSerializerOptions.Web)?.HasTimedLaundryHold == false);
                if (capabilities.OutfitLaundryProtocol < (hasSelectiveLaundry ? 2 : 1) || hasLooks && capabilities.WearLookProtocol < 1 ||
                    current.Outbox.Any(o => o.Kind == SyncOperationKind.UndoWear) && capabilities.WearUndoProtocol < 1)
                    return new(SyncStatus.CompatibilityRequired, []);
            }
            var compatible = current.Outbox.Where(o =>
            {
                if (o.EntityKind != SyncEntityKind.OutfitPreference) return true;
                var value = JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(o.PayloadJson, JsonSerializerOptions.Web);
                return brandCapabilities.RecommendationProtocol >= Math.Max(1, value?.PreferenceProtocol ?? 0) &&
                    brandCapabilities.SuperLikeProtocol >= (value?.SuperLikeProtocol ?? 0);
            }).ToArray();
            var heldForCompatibility = compatible.Length != current.Outbox.Count;
            if (compatible.Length > 0)
            {
                stage = SyncStage.Push;
                var confirmed = new List<SyncOperationReceipt>();
                foreach (var batch in SyncPushBatching.Create(compatible))
                {
                    if ((await local.ReadAsync(cancellationToken)).DeviceId != current.DeviceId)
                        return new(SyncStatus.AuthenticationRequired, []);
                    confirmed.AddRange(await api.PushAsync(new SyncPushRequest(batch) { BrandCatalogProtocol = brandCapabilities.BrandCatalogProtocol,
                        RecommendationProtocol = brandCapabilities.RecommendationProtocol }, cancellationToken));
                }
                receipts = confirmed;
                LaundryReceiptValidation.EnsureCompleteGroups(compatible, receipts, requireAllGroups: true);
            }

            stage = SyncStage.Pull;
            var pull = await api.PullAsync(current.Cursor, cancellationToken);
            var authoritative = current.Cursor == 0;
            // Rejections need an authoritative entity snapshot, including revisions already consumed.
            // If recovery fails no receipt is acknowledged, so the same idempotent operations can recover later.
            if (receipts.Any(r => r.Status == SyncApplyStatus.Rejected) || current.ChangeReviews.Any(r => r.RemotePayloadJson is null && !r.RemoteAbsenceConfirmed))
            { pull = await api.PullAsync(0, cancellationToken); authoritative = true; }
            // Bind the CAS to the device which actually submitted the push. A
            // logout/re-pair during the request must not project into its replacement.
            stage = SyncStage.ApplyLocal;
            if (!await ApplyResultsAsync(current.DeviceId, receipts, pull, authoritative, cancellationToken))
                return new(SyncStatus.AuthenticationRequired, []);

            var saved = await local.ReadAsync(cancellationToken);
            if (saved.DeviceId != current.DeviceId) return new(SyncStatus.AuthenticationRequired, []);
            if (heldForCompatibility) return new(SyncStatus.CompatibilityRequired, receipts);
            return new(saved.Outbox.Count > 0 || saved.ChangeReviews.Count > 0
                ? SyncStatus.PendingChanges : SyncStatus.Synchronized, receipts);
        }
        catch (HttpRequestException)
        {
            return new(current.Outbox.Count == 0 && current.ChangeReviews.Count == 0 ? SyncStatus.Offline : SyncStatus.OfflineWithPendingChanges, [])
                { Failure = new("connection_unavailable", stage) };
        }
        catch (SyncApiException error) when (IsAuthenticationFailure(error.Code))
        {
            return new(SyncStatus.AuthenticationRequired, []) { Failure = new(error.Code, stage) };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (SyncApiException error)
        {
            return new(SyncStatus.Failed, []) { Failure = new(error.Code, stage) };
        }
        catch (LocalStoreContentionException)
        {
            return new(SyncStatus.Failed, []) { Failure = new("local_snapshot_conflict", stage) };
        }
        catch (InvalidDataException) { return new(SyncStatus.Failed, []) { Failure = new("invalid_sync_data", stage) }; }
        catch (JsonException) { return new(SyncStatus.Failed, []) { Failure = new("invalid_sync_data", stage) }; }
        catch (JSException) { return new(SyncStatus.Failed, []) { Failure = new("local_storage_unavailable", stage) }; }
        catch (IOException) { return new(SyncStatus.Failed, []) { Failure = new("local_storage_unavailable", stage) }; }
    }

    private async Task<bool> ApplyResultsAsync(Guid? device, IReadOnlyList<SyncOperationReceipt> receipts,
        SyncPullResponse pull, bool authoritative, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(ct);
            if (current.DeviceId != device) return false;
            var next = LocalWardrobeState.ApplyRemote(current, receipts, pull, authoritative);
            if (await local.TrySaveSnapshotAsync(current, next, ct)) return true;
        }
        throw new LocalStoreContentionException();
    }

    private static bool IsAuthenticationFailure(string code) =>
        string.Equals(code, "device_session_required", StringComparison.Ordinal) ||
        string.Equals(code, "security_request_rejected", StringComparison.Ordinal);
}

public sealed record WebSyncResult(SyncStatus Status, IReadOnlyList<SyncOperationReceipt> Receipts)
{
    public SyncFailure? Failure { get; init; }
}
