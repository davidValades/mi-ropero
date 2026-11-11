using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.State;

public sealed partial class PwaWardrobeState(ILocalWardrobeStore local, WebSyncClient sync, TimeProvider? timeProvider = null, IClientDateProvider? clientDateProvider = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly Dictionary<Guid, SyncOperationReceipt> _observedSyncReceipts = [];

    public LocalWardrobeState Local { get; private set; } = LocalWardrobeState.Empty;
    public IReadOnlyCollection<ClothingItem> VisibleGarments { get; private set; } = [];
    public IReadOnlyList<StyledOutfit> Groups { get; private set; } = [];
    public OutfitComposer? Composer { get; private set; }
    public string? SelectedBaseId { get; private set; }
    public SyncStatus LastSyncStatus { get; private set; } = SyncStatus.Offline;
    public SyncFailure? LastSyncFailure { get; private set; }
    public event Action? Changed;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        var saved = await local.ReadAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        Replace(saved);
    }

    public async Task<SyncStatus> SynchronizeAsync(CancellationToken cancellationToken)
    {
        var device = (await local.ReadAsync(cancellationToken)).DeviceId;
        var result = await sync.SynchronizeWithReceiptsAsync(cancellationToken);
        var saved = await local.ReadAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        LastSyncStatus = saved.DeviceId == device ? result.Status : SyncStatus.AuthenticationRequired;
        LastSyncFailure = saved.DeviceId == device ? result.Failure : null;
        Replace(saved);
        if (device is not null && saved.DeviceId == device)
            foreach (var receipt in result.Receipts) _observedSyncReceipts[receipt.OperationId] = receipt;
        Changed?.Invoke();
        return LastSyncStatus;
    }

    public IReadOnlyList<ClothingItem> Filter(CatalogFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        return VisibleGarments.Where(filter.Matches).OrderBy(item => item.Category).ThenBy(item => item.Id, StringComparer.Ordinal).ToArray();
    }

    public Task SelectBaseAsync(string garmentId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var baseGarment = VisibleGarments.SingleOrDefault(item => string.Equals(item.Id, garmentId, StringComparison.Ordinal))
            ?? throw new ArgumentException("La prenda base no está disponible en este dispositivo.", nameof(garmentId));

        SelectedBaseId = baseGarment.Id;
        Groups = StyledOutfitEngine.GetFor(baseGarment, VisibleGarments, includeSwimwear: true, now: _timeProvider.GetUtcNow());
        Composer = new OutfitComposer(VisibleGarments, baseGarment.Id, clock: _timeProvider);
        return Task.CompletedTask;
    }

    public void ChooseComposerItem(OutfitSlot group, string? garmentId)
    {
        if (Composer is null)
            throw new InvalidOperationException("Elige primero una prenda base.");

        Composer.Choose(group, garmentId);
    }

    public Task SaveOutfitAsync(string name, CancellationToken cancellationToken)
        => SaveOutfitAsync(name, Composer ?? throw new InvalidOperationException("Elige primero una prenda base."), cancellationToken);

    public async Task SaveOutfitAsync(string name, OutfitComposer draft, CancellationToken cancellationToken)
        => await SaveCoreAsync(name, draft, null, null, cancellationToken);

    public Task<OutfitSnapshot> SaveOutfitAsync(OutfitEditorSession session, CancellationToken cancellationToken)
        => SaveSessionAsync(session, cancellationToken, false);

    public Task<OutfitSnapshot> SaveDraftAsync(OutfitEditorSession session, CancellationToken cancellationToken)
        => SaveSessionAsync(session, cancellationToken, true);

    private async Task<OutfitSnapshot> SaveSessionAsync(OutfitEditorSession session, CancellationToken cancellationToken, bool allowIncomplete)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.CanEdit || session.Composer is null) throw new InvalidOperationException("Repara las piezas del conjunto antes de guardar.");
        var submitted = session.CaptureForSave();
        OutfitSnapshot saved;
        try
        {
            saved = await SaveCoreAsync(submitted.Name, submitted.Composer!,
                submitted.Mode == OutfitEditMode.Edit ? submitted.Source : null, submitted.IntendedIds, cancellationToken, allowIncomplete);
        }
        catch (InvalidOperationException)
        {
            // Keep the user's name/references, but expose repairs using the latest catalog.
            await LoadAsync(cancellationToken);
            session.Refresh(Local);
            throw;
        }
        session.MarkSaved(saved, submitted);
        return saved;
    }

    private async Task<OutfitSnapshot> SaveCoreAsync(string name, OutfitComposer draft, OutfitSnapshot? expected,
        IReadOnlyList<string>? intendedIds, CancellationToken cancellationToken, bool allowIncomplete = false)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("El nombre del outfit es obligatorio.", nameof(name));
        ArgumentNullException.ThrowIfNull(draft);
        var submittedIds = (intendedIds ?? draft.Build().Items.Select(item => item.Id).ToArray()).ToArray();
        var outfitId = expected?.Id ?? "O-" + Guid.NewGuid().ToString("N");
        var operationId = Guid.NewGuid();
        for (var attempt = 0; attempt < 5; attempt++)
        {
        var current = await local.ReadAsync(cancellationToken);
        if (expected is not null && (!current.Outfits.TryGetValue(expected.Id, out var existing) ||
            existing.Version != expected.Version || existing.Name != expected.Name || existing.IsDeleted != expected.IsDeleted ||
            !existing.ItemIds.Order(StringComparer.Ordinal).SequenceEqual(expected.ItemIds.Order(StringComparer.Ordinal))))
            throw new OutfitChangedException();
        if (submittedIds.Any(id =>
            !current.Garments.TryGetValue(id, out var item) || item.IsDeleted || EffectiveAvailability(item) != Availability.Available))
            throw new InvalidOperationException("Una pieza ya no está disponible. Reemplázala o quítala antes de guardar.");
        if (draft.AnchorId is { } anchorId &&
            (!current.Garments.TryGetValue(anchorId, out var anchor) || anchor.IsDeleted ||
             EffectiveAvailability(anchor) != Availability.Available || anchor.Category != draft.AnchorCategory ||
             !draft.Build().Items.Any(item => item.Id == anchorId)))
            throw new InvalidOperationException("La prenda base ya no está disponible. Vuelve a abrirla antes de crear el outfit.");
        draft.RefreshWardrobe(WebCatalogMapper.ToDomain(current.Garments.Values.Select(g => g with { Availability = EffectiveAvailability(g) })));
        var built = draft.Build();
        if (!submittedIds.Order(StringComparer.Ordinal).SequenceEqual(built.Items.Select(item => item.Id).Order(StringComparer.Ordinal)))
            throw new InvalidOperationException("Una pieza ha cambiado y ya no encaja en este conjunto. Reemplázala o quítala explícitamente antes de guardar.");
        if (built.Items.Count == 0 || !allowIncomplete && !built.IsComplete)
            throw new InvalidOperationException("Completa las piezas necesarias con prendas disponibles antes de guardar el outfit.");

        if (current.DeviceId is not Guid deviceId || deviceId == Guid.Empty)
            throw new InvalidOperationException("Necesitas iniciar sesión antes de guardar un outfit.");

        var version = expected?.Version ?? 0;
        var outfit = new OutfitSnapshot(outfitId, name.Trim(), built.Items.Select(item => item.Id).ToArray(), false, version);
        var changedAt = _timeProvider.GetUtcNow();
        var previousTime = current.Outbox.Where(o => o.EntityKind == SyncEntityKind.Outfit && o.EntityId == outfitId)
            .Select(o => o.ClientChangedAtUtc).DefaultIfEmpty(DateTimeOffset.MinValue).Max();
        if (changedAt <= previousTime) changedAt = previousTime.AddMilliseconds(1);
        var operation = new SyncOperation(
            operationId,
            deviceId,
            SyncEntityKind.Outfit,
            outfitId,
            SyncOperationKind.Upsert,
            version,
            changedAt,
            JsonSerializer.Serialize(outfit, Json));
        var outfits = new Dictionary<string, OutfitSnapshot>(current.Outfits, StringComparer.Ordinal)
        {
            [outfitId] = outfit
        };
        var next = current with
        {
            Outfits = outfits,
            Outbox = [.. current.Outbox, operation]
        };

        if (!await local.TrySaveSnapshotAsync(current, next, cancellationToken)) continue;
        Replace(next);
        return outfit;
        }
        throw new LocalStoreContentionException();
    }

    public async Task DeleteOutfitAsync(OutfitSnapshot expected, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expected);
        var operationId = Guid.NewGuid();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var current = await local.ReadAsync(cancellationToken);
            if (!current.Outfits.TryGetValue(expected.Id, out var existing)) throw new OutfitChangedException();
            if (existing.IsDeleted) { Replace(current); return; }
            if (existing.Version != expected.Version || existing.Name != expected.Name ||
                !existing.ItemIds.Order(StringComparer.Ordinal).SequenceEqual(expected.ItemIds.Order(StringComparer.Ordinal)))
                throw new OutfitChangedException();
            if (current.DeviceId is not Guid deviceId || deviceId == Guid.Empty)
                throw new InvalidOperationException("Necesitas iniciar sesión antes de eliminar un outfit.");
            var deleted = existing with { IsDeleted = true };
            var changedAt = _timeProvider.GetUtcNow();
            var previousTime = current.Outbox.Where(o => o.EntityKind == SyncEntityKind.Outfit && o.EntityId == expected.Id)
                .Select(o => o.ClientChangedAtUtc).DefaultIfEmpty(DateTimeOffset.MinValue).Max();
            if (changedAt <= previousTime) changedAt = previousTime.AddMilliseconds(1);
            var operation = new SyncOperation(operationId, deviceId, SyncEntityKind.Outfit, expected.Id,
                SyncOperationKind.Delete, existing.Version, changedAt, JsonSerializer.Serialize(deleted, Json));
            var next = current with
            {
                Outfits = new Dictionary<string, OutfitSnapshot>(current.Outfits, StringComparer.Ordinal) { [expected.Id] = deleted },
                Outbox = [.. current.Outbox, operation]
            };
            if (!await local.TrySaveSnapshotAsync(current, next, cancellationToken)) continue;
            Replace(next);
            return;
        }
        throw new LocalStoreContentionException();
    }

    public GarmentSnapshot? FindGarmentSnapshot(string garmentId) =>
        Local.Garments.GetValueOrDefault(garmentId) is { IsDeleted: false } garment ? garment : null;

    public OutfitSnapshot? FindOutfitSnapshot(string outfitId) => Local.Outfits.GetValueOrDefault(outfitId) is { IsDeleted: false } outfit ? outfit : null;
    public IReadOnlyList<OutfitSnapshot> FilterOutfits(string? query) => Local.Outfits.Values.Where(o => !o.IsDeleted &&
        (string.IsNullOrWhiteSpace(query) || System.Globalization.CultureInfo.CurrentCulture.CompareInfo.IndexOf(o.Name, query.Trim(),
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0))
        .OrderBy(o => o.Name, StringComparer.CurrentCulture).ThenBy(o => o.Id, StringComparer.Ordinal).ToArray();

    private void Replace(LocalWardrobeState localState)
    {
        if (Local.DeviceId != localState.DeviceId) _observedSyncReceipts.Clear();
        Local = localState.Normalize();
        DisplayGarments = Local.Garments.Values.Select(g => BrandDisplayResolver.Resolve(g, Local.Brands)).ToArray();
        VisibleGarments = WebCatalogMapper.ToDomain(DisplayGarments.Select(g => g with
            { Availability = LaundryPolicy.EffectiveAvailability(g.Availability, g.Laundry, _timeProvider.GetUtcNow()) }));
        Changed?.Invoke();

        if (SelectedBaseId is null)
            return;

        var selected = VisibleGarments.SingleOrDefault(item => item.Id == SelectedBaseId);
        if (selected is null)
        {
            SelectedBaseId = null;
            Groups = [];
            Composer = null;
            return;
        }

        Groups = StyledOutfitEngine.GetFor(selected, VisibleGarments, includeSwimwear: true, now: _timeProvider.GetUtcNow());
        Composer ??= new OutfitComposer(VisibleGarments, selected.Id, clock: _timeProvider);
        Composer.RefreshWardrobe(VisibleGarments);
    }
}
