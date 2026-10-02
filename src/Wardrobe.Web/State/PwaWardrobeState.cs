using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Sync;

namespace Wardrobe.Web.State;

public sealed class PwaWardrobeState(ILocalWardrobeStore local, WebSyncClient sync, TimeProvider? timeProvider = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public LocalWardrobeState Local { get; private set; } = LocalWardrobeState.Empty;
    public IReadOnlyCollection<ClothingItem> VisibleGarments { get; private set; } = [];
    public IReadOnlyList<StyledOutfit> Groups { get; private set; } = [];
    public OutfitComposer? Composer { get; private set; }
    public string? SelectedBaseId { get; private set; }
    public SyncStatus LastSyncStatus { get; private set; } = SyncStatus.Offline;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        Replace(await local.ReadAsync(cancellationToken));
    }

    public async Task<SyncStatus> SynchronizeAsync(CancellationToken cancellationToken)
    {
        LastSyncStatus = await sync.SynchronizeAsync(cancellationToken);
        await LoadAsync(cancellationToken);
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
        Groups = StyledOutfitEngine.GetFor(baseGarment, VisibleGarments, includeSwimwear: true);
        Composer = new OutfitComposer(VisibleGarments, baseGarment.Id);
        return Task.CompletedTask;
    }

    public void ChooseComposerItem(CategoryGroup group, string? garmentId)
    {
        if (Composer is null)
            throw new InvalidOperationException("Elige primero una prenda base.");

        Composer.Choose(group, garmentId);
    }

    public Task SaveOutfitAsync(string name, CancellationToken cancellationToken)
        => SaveOutfitAsync(name, Composer ?? throw new InvalidOperationException("Elige primero una prenda base."), cancellationToken);

    public async Task SaveOutfitAsync(string name, OutfitComposer draft, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("El nombre del outfit es obligatorio.", nameof(name));
        ArgumentNullException.ThrowIfNull(draft);
        var current = await local.ReadAsync(cancellationToken);
        if (draft.AnchorId is { } anchorId &&
            (!current.Garments.TryGetValue(anchorId, out var anchor) || anchor.IsDeleted ||
             anchor.Availability != Availability.Available || anchor.Category != draft.AnchorCategory ||
             !draft.Build().Items.Any(item => item.Id == anchorId)))
            throw new InvalidOperationException("La prenda base ya no está disponible. Vuelve a abrirla antes de crear el outfit.");
        draft.RefreshWardrobe(WebCatalogMapper.ToDomain(current.Garments.Values));
        var built = draft.Build();
        if (!built.IsComplete)
            throw new InvalidOperationException("Completa las piezas necesarias con prendas disponibles antes de guardar el outfit.");

        if (current.DeviceId is not Guid deviceId || deviceId == Guid.Empty)
            throw new InvalidOperationException("Necesitas iniciar sesión antes de guardar un outfit.");

        var outfitId = "O-" + Guid.NewGuid().ToString("N");
        var outfit = new OutfitSnapshot(outfitId, name.Trim(), built.Items.Select(item => item.Id).ToArray(), false, 0);
        var operation = new SyncOperation(
            Guid.NewGuid(),
            deviceId,
            SyncEntityKind.Outfit,
            outfitId,
            SyncOperationKind.Upsert,
            0,
            _timeProvider.GetUtcNow(),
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

        await local.SaveSnapshotAsync(next, cancellationToken);
        Replace(next);
    }

    public GarmentSnapshot? FindGarmentSnapshot(string garmentId) =>
        Local.Garments.GetValueOrDefault(garmentId) is { IsDeleted: false } garment ? garment : null;

    private void Replace(LocalWardrobeState localState)
    {
        Local = localState.Normalize();
        VisibleGarments = WebCatalogMapper.ToDomain(Local.Garments.Values);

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

        Groups = StyledOutfitEngine.GetFor(selected, VisibleGarments, includeSwimwear: true);
        Composer ??= new OutfitComposer(VisibleGarments, selected.Id);
        Composer.RefreshWardrobe(VisibleGarments);
    }
}
