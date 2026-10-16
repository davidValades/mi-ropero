using Wardrobe.Contracts;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.Tests.Fakes;

internal sealed class ScriptedWardrobeApiClient : IWardrobeApiClient
{
    public SyncCapabilities Capabilities { get; init; } = new(1, 1) { WearLookProtocol = 1 };
    public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken ct) => Task.FromResult(Capabilities);
    public Func<CancellationToken, Task<OutfitPreferenceCatalogSnapshot>> OnPreferences { get; init; } =
        _ => Task.FromResult(new OutfitPreferenceCatalogSnapshot(0, []));
    public Task<OutfitPreferenceCatalogSnapshot> GetOutfitPreferencesAsync(CancellationToken ct) => OnPreferences(ct);
    public Func<SyncPushRequest, CancellationToken, Task<IReadOnlyList<SyncOperationReceipt>>> OnPush { get; init; } =
        (r, _) => Task.FromResult<IReadOnlyList<SyncOperationReceipt>>(r.Operations.Select(o => new SyncOperationReceipt(o.OperationId, SyncApplyStatus.Applied, 1, null)).ToArray());
    public Func<long, CancellationToken, Task<SyncPullResponse>> OnPull { get; init; } = (cursor, _) => Task.FromResult(new SyncPullResponse(cursor, []));
    public List<SyncPushRequest> Requests { get; } = [];
    public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken ct) { Requests.Add(request); return OnPush(request, ct); }
    public Task<SyncPullResponse> PullAsync(long afterRevision, CancellationToken ct) => OnPull(afterRevision, ct);
}
