using System.Text.Json;
using Microsoft.JSInterop;
using Wardrobe.Contracts;
using Wardrobe.Domain;

namespace Wardrobe.Web.Offline;

public sealed class LocalStoreContentionException() : InvalidOperationException("Hay otro cambio en curso. Vuelve a intentarlo; tus datos siguen guardados.");

public sealed class IndexedDbWardrobeStore : ILocalWardrobeStore, IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IJSRuntime _javascript;
    private Task<IJSObjectReference>? _module;

    public IndexedDbWardrobeStore(IJSRuntime javascript)
    {
        _javascript = javascript;
    }

    public async Task<LocalWardrobeState> ReadAsync(CancellationToken cancellationToken)
    {
        var json = await (await ModuleAsync()).InvokeAsync<string>("read", cancellationToken);
        var envelope = JsonSerializer.Deserialize<PersistedEnvelope>(json, Json) ?? PersistedEnvelope.Empty;
        var state = envelope.State?.ToLocalState(envelope.Outbox ?? []) ?? LocalWardrobeState.Empty with { Outbox = envelope.Outbox ?? [] };
        return state.Normalize();
    }

    public async Task SaveSnapshotAsync(LocalWardrobeState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        var normalized = state.Normalize();
        await (await ModuleAsync()).InvokeVoidAsync(
            "saveSnapshot",
            cancellationToken,
            JsonSerializer.Serialize(PersistedState.From(normalized), Json),
            JsonSerializer.Serialize(normalized.Outbox, Json));
    }

    public async Task EnqueueAsync(SyncOperation operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        _ = (LocalWardrobeState.Empty with { Outbox = [operation] }).Normalize();
        await (await ModuleAsync()).InvokeVoidAsync("enqueue", cancellationToken, JsonSerializer.Serialize(operation, Json));
    }

    public async Task<bool> TrySaveSnapshotAsync(LocalWardrobeState expected, LocalWardrobeState next, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(next);
        var before = expected.Normalize();
        var after = next.Normalize();
        return await (await ModuleAsync()).InvokeAsync<bool>("trySaveSnapshot", cancellationToken,
            JsonSerializer.Serialize(new PersistedEnvelope(PersistedState.From(before), before.Outbox), Json),
            JsonSerializer.Serialize(new PersistedEnvelope(PersistedState.From(after), after.Outbox), Json));
    }

    public async Task<IReadOnlyList<SyncOperation>> GetOutboxAsync(CancellationToken cancellationToken) =>
        (await ReadAsync(cancellationToken)).Outbox;

    public async Task MarkAppliedAsync(IEnumerable<Guid> operationIds, long cursor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operationIds);
        if (cursor < 0)
            throw new ArgumentOutOfRangeException(nameof(cursor));
        var identifiers = operationIds.Where(identifier => identifier != Guid.Empty).Select(identifier => identifier.ToString("D")).Distinct().ToArray();
        await (await ModuleAsync()).InvokeVoidAsync("markApplied", cancellationToken, identifiers, cursor);
    }

    public async Task ApplyRemoteAsync(IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull, CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = await ReadAsync(cancellationToken);
            var merged = LocalWardrobeState.ApplyRemote(current, receipts, pull);
            if (await TrySaveSnapshotAsync(current, merged, cancellationToken)) return;
        }
        throw new LocalStoreContentionException();
    }

    public async Task ClearForSignOutAsync(CancellationToken cancellationToken) =>
        await (await ModuleAsync()).InvokeVoidAsync("clearForSignOut", cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_module is not null)
        {
            var module = await _module;
            await module.DisposeAsync();
        }
    }

    private Task<IJSObjectReference> ModuleAsync() =>
        _module ??= _javascript.InvokeAsync<IJSObjectReference>("import", "./js/wardrobe-indexeddb.js").AsTask();

    private sealed record PersistedEnvelope(PersistedState? State, IReadOnlyList<SyncOperation>? Outbox)
    {
        public static PersistedEnvelope Empty { get; } = new(null, []);
    }

    private sealed record PersistedState(
        long Cursor,
        Guid? DeviceId,
        bool IsOfflineEligible,
        IReadOnlyDictionary<string, GarmentSnapshot> Garments,
        IReadOnlyDictionary<string, OutfitSnapshot> Outfits,
        string[]? FavoriteItemIds,
        IReadOnlyList<WearSnapshot> WearHistory,
        IReadOnlyDictionary<Guid, string>? PendingBasePayloads = null,
        IReadOnlyDictionary<string, long>? WearVersions = null,
        IReadOnlyList<LocalChangeReview>? ChangeReviews = null,
        IReadOnlyList<WearLookSnapshot>? WearLooks = null,
        IReadOnlyDictionary<Guid, long>? WearLookVersions = null,
        IReadOnlyDictionary<string, WearSourceProvenance>? WearSources = null,
        IReadOnlyDictionary<Guid, WearLookProjection>? WearLookProjections = null,
        IReadOnlyDictionary<Guid, BrandSnapshot>? Brands = null,
        long BrandCatalogRevision = 0,
        bool BrandCatalogInitialized = false,
        IReadOnlyDictionary<string, OutfitPreferenceSnapshot>? OutfitPreferences = null,
        bool OutfitPreferencesInitialized = false,
        long OutfitPreferenceRevision = 0,
        IReadOnlyDictionary<string, OutfitPreferenceSnapshot>? CanonicalOutfitPreferences = null,
        IReadOnlyDictionary<Guid, LaundryHold>? PendingUndoLaundry = null,
        int RecommendationProtocol = 0,
        Guid? RecommendationCapabilityDeviceId = null,
        int SuperLikeProtocol = 0,
        bool SuperLikeCatalogInitialized = false)
    {
        public static PersistedState From(LocalWardrobeState state) => new(
            state.Cursor,
            state.DeviceId,
            state.IsOfflineEligible,
            state.Garments,
            state.Outfits,
            state.FavoriteItemIds.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
            state.WearHistory, state.PendingBasePayloads, state.WearVersions, state.ChangeReviews,
            state.WearLooks, state.WearLookVersions, state.WearSources, state.WearLookProjections,
            state.Brands, state.BrandCatalogRevision, state.BrandCatalogInitialized,
            state.OutfitPreferences, state.OutfitPreferencesInitialized, state.OutfitPreferenceRevision, state.CanonicalOutfitPreferences,
            state.PendingUndoLaundry, state.RecommendationProtocol, state.RecommendationCapabilityDeviceId, state.SuperLikeProtocol, state.SuperLikeCatalogInitialized);

        public LocalWardrobeState ToLocalState(IReadOnlyList<SyncOperation> outbox) => new(
            Cursor,
            DeviceId,
            IsOfflineEligible,
            Garments ?? new Dictionary<string, GarmentSnapshot>(StringComparer.Ordinal),
            Outfits ?? new Dictionary<string, OutfitSnapshot>(StringComparer.Ordinal),
            new HashSet<string>(FavoriteItemIds ?? [], StringComparer.Ordinal),
            WearHistory ?? [],
            outbox)
        {
            RecommendationProtocol = RecommendationProtocol,
            SuperLikeProtocol = SuperLikeProtocol,
            SuperLikeCatalogInitialized = SuperLikeCatalogInitialized,
            RecommendationCapabilityDeviceId = RecommendationCapabilityDeviceId,
            PendingBasePayloads = PendingBasePayloads ?? new Dictionary<Guid, string>(),
            WearVersions = WearVersions ?? new Dictionary<string, long>(StringComparer.Ordinal),
            ChangeReviews = ChangeReviews ?? [],
            WearLooks = WearLooks ?? [],
            WearLookVersions = WearLookVersions ?? new Dictionary<Guid, long>(),
            WearSources = WearSources ?? new Dictionary<string, WearSourceProvenance>(StringComparer.Ordinal),
            WearLookProjections = WearLookProjections ?? new Dictionary<Guid, WearLookProjection>(),
            Brands = Brands ?? new Dictionary<Guid, BrandSnapshot>(),
            BrandCatalogRevision = BrandCatalogRevision,
            BrandCatalogInitialized = BrandCatalogInitialized,
            OutfitPreferences = OutfitPreferences ?? new Dictionary<string, OutfitPreferenceSnapshot>(StringComparer.Ordinal),
            OutfitPreferencesInitialized = OutfitPreferencesInitialized,
            OutfitPreferenceRevision = OutfitPreferenceRevision,
            CanonicalOutfitPreferences = CanonicalOutfitPreferences ?? new Dictionary<string, OutfitPreferenceSnapshot>(StringComparer.Ordinal),
            PendingUndoLaundry = PendingUndoLaundry ?? new Dictionary<Guid, LaundryHold>()
        };
    }
}
