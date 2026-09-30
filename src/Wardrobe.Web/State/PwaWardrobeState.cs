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
        Groups = StyledOutfitEngine.GetFor(baseGarment, VisibleGarments);
        Composer = new OutfitComposer(VisibleGarments, baseGarment.Id);
        return Task.CompletedTask;
    }

    public void ChooseComposerItem(CategoryGroup group, string? garmentId)
    {
        if (Composer is null)
            throw new InvalidOperationException("Elige primero una prenda base.");

        Composer.Choose(group, garmentId);
    }

    public async Task SaveOutfitAsync(string name, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("El nombre del outfit es obligatorio.", nameof(name));
        if (Composer is null)
            throw new InvalidOperationException("Elige primero una prenda base.");

        var built = Composer.Build();
        if (!built.IsComplete)
            throw new InvalidOperationException("Completa camiseta o camisa, pantalón y calzado antes de guardar el outfit.");

        var current = await local.ReadAsync(cancellationToken);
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

        Groups = StyledOutfitEngine.GetFor(selected, VisibleGarments);
        Composer ??= new OutfitComposer(VisibleGarments, selected.Id);
        Composer.RefreshWardrobe(VisibleGarments);
    }
}
