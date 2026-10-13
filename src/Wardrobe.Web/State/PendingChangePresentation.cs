using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;

namespace Wardrobe.Web.State;

/// <summary>Turns opaque queued sync operations into short, visual cards for settings.</summary>
public sealed record PendingChangeCard(
    Guid OperationId,
    string Action,
    string Title,
    string Detail,
    IReadOnlyList<PhotoSnapshot> Photos,
    bool NeedsReview,
    bool RequiresGroupReconfirmation = false,
    Guid? GroupId = null,
    IReadOnlyList<string>? CapturedItems = null,
    bool SourceOutfitAvailable = false);

public static class PendingChangePresentation
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IReadOnlyList<PendingChangeCard> Create(LocalWardrobeState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var queued = CreateCards(state, state.Outbox, false);
        var reviews = CreateCards(state, state.ChangeReviews.Select(review => review.Attempted), true);
        // Reviews need attention first; normal queued changes retain their chronological outbox order.
        return reviews.Concat(queued).ToArray();
    }

    private static IReadOnlyList<PendingChangeCard> CreateCards(LocalWardrobeState state, IEnumerable<SyncOperation> operations, bool needsReview)
    {
        var cards = new List<PendingChangeCard>();
        var groups = new HashSet<Guid>();
        foreach (var operation in operations)
        {
            if (TryReadUsageGroup(operation, out var group))
            {
                if (groups.Add(group.Id)) cards.Add(UsageGroupCard(state, operation, group, needsReview));
                continue;
            }
            cards.Add(CreateCard(state, operation, needsReview));
        }
        return cards;
    }

    private static PendingChangeCard CreateCard(LocalWardrobeState state, SyncOperation operation, bool needsReview) => operation.EntityKind switch
    {
        SyncEntityKind.Garment => GarmentCard(state, operation, needsReview),
        SyncEntityKind.Outfit => OutfitCard(state, operation, needsReview),
        SyncEntityKind.Favorite => FavoriteCard(state, operation, needsReview),
        SyncEntityKind.Wear => WearCard(state, operation, needsReview),
        _ => new(operation.OperationId, "Cambio pendiente", "Cambio sin clasificar", "Se sincronizará cuando tengas conexión.", [], needsReview)
    };

    private static PendingChangeCard GarmentCard(LocalWardrobeState state, SyncOperation operation, bool needsReview)
    {
        var garment = Read<GarmentSnapshot>(operation.PayloadJson) ?? state.Garments.GetValueOrDefault(operation.EntityId);
        var title = GarmentTitle(garment, operation.EntityId);
        var detail = garment?.Category ?? "Prenda";
        var action = operation.Kind switch
        {
            SyncOperationKind.Delete => "Eliminar prenda",
            SyncOperationKind.Restore => "Recuperar prenda",
            SyncOperationKind.SetLaundryAvailability => "Actualizar lavado",
            _ when operation.BaseVersion == 0 => "Nueva prenda",
            _ => "Actualizar prenda"
        };
        return new(operation.OperationId, action, title, detail, DisplayPhotos(garment?.Photos), needsReview);
    }

    private static PendingChangeCard OutfitCard(LocalWardrobeState state, SyncOperation operation, bool needsReview)
    {
        var outfit = Read<OutfitSnapshot>(operation.PayloadJson) ?? state.Outfits.GetValueOrDefault(operation.EntityId);
        var action = operation.Kind switch
        {
            SyncOperationKind.Delete => "Eliminar conjunto",
            SyncOperationKind.Restore => "Recuperar conjunto",
            _ when operation.BaseVersion == 0 => "Nuevo conjunto",
            _ => "Actualizar conjunto"
        };
        var pieces = outfit?.ItemIds
            .Select(id => state.Garments.GetValueOrDefault(id))
            .Select(garment => CatalogCoverRotation.SelectDisplayPhoto(garment?.Photos ?? []))
            .Where(photo => photo is not null)
            .Cast<PhotoSnapshot>()
            .Take(4)
            .ToArray() ?? [];
        return new(operation.OperationId, action, outfit?.Name ?? "Conjunto", outfit is null ? "Conjunto" : $"{outfit.ItemIds.Count} prendas", pieces, needsReview);
    }

    private static PendingChangeCard FavoriteCard(LocalWardrobeState state, SyncOperation operation, bool needsReview)
    {
        var garment = state.Garments.GetValueOrDefault(operation.EntityId);
        var action = operation.Kind == SyncOperationKind.Delete ? "Quitar de favoritas" : "Guardar como favorita";
        return new(operation.OperationId, action, GarmentTitle(garment, operation.EntityId), garment?.Category ?? "Prenda", DisplayPhotos(garment?.Photos), needsReview);
    }

    private static PendingChangeCard WearCard(LocalWardrobeState state, SyncOperation operation, bool needsReview)
    {
        var garmentId = operation.EntityId.Split('|', 2)[0];
        var garment = state.Garments.GetValueOrDefault(garmentId);
        var action = operation.Kind switch
        {
            SyncOperationKind.UndoWear => "Deshacer uso",
            SyncOperationKind.Delete => "Quitar uso registrado",
            SyncOperationKind.WearWithLaundry => "Registrar uso y lavado",
            _ => "Registrar uso"
        };
        return new(operation.OperationId, action, GarmentTitle(garment, garmentId), garment?.Category ?? "Prenda", DisplayPhotos(garment?.Photos), needsReview);
    }

    private static PendingChangeCard UsageGroupCard(LocalWardrobeState state, SyncOperation operation, WearLookSnapshot look, bool needsReview)
    {
        var photos = look.ItemIds
            .Select(id => state.Garments.GetValueOrDefault(id))
            .Select(garment => CatalogCoverRotation.SelectDisplayPhoto(garment?.Photos ?? []))
            .Where(photo => photo is not null)
            .Cast<PhotoSnapshot>()
            .Take(4)
            .ToArray();
        var title = look.SourceOutfitName ?? (look.ItemIds.Count == 1 ? GarmentTitle(state.Garments.GetValueOrDefault(look.ItemIds[0]), look.ItemIds[0]) : "Look registrado");
        var detail = $"{look.Date:dd/MM/yyyy} · {look.ItemIds.Count} prendas";
        var items = look.ItemIds.Select(id =>
        {
            var garment = state.Garments.GetValueOrDefault(id);
            var name = garment is null || garment.IsDeleted ? "Prenda no disponible" : GarmentTitle(garment, id);
            return id + " · " + name;
        }).ToArray();
        var sourceAvailable = look.SourceOutfitId is { } sourceId && state.Outfits.GetValueOrDefault(sourceId) is { IsDeleted: false };
        return new(operation.OperationId, needsReview ? "Uso y lavado rechazados" : "Uso y lavado pendientes", title, detail, photos, needsReview, needsReview,
            look.Id, items, sourceAvailable);
    }

    internal static bool TryReadUsageGroup(SyncOperation operation, out WearLookSnapshot look)
    {
        look = default!;
        if (operation.Kind != SyncOperationKind.WearWithLaundry) return false;
        var envelope = Read<WearWithLaundrySnapshot>(operation.PayloadJson);
        if (envelope?.Look is null) return false;
        look = envelope.Look;
        return true;
    }

    private static IReadOnlyList<PhotoSnapshot> DisplayPhotos(IReadOnlyList<PhotoSnapshot>? photos)
    {
        var photo = photos is null ? null : CatalogCoverRotation.SelectDisplayPhoto(photos);
        return photo is null ? [] : [photo];
    }

    private static string GarmentTitle(GarmentSnapshot? garment, string fallback)
        => string.Join(" ", new[] { garment?.Brand, garment?.Model }.Where(value => !string.IsNullOrWhiteSpace(value))) switch
        {
            { Length: > 0 } title => title,
            _ => garment?.Category ?? fallback
        };

    private static T? Read<T>(string json)
    {
        try { return JsonSerializer.Deserialize<T>(json, Json); }
        catch (JsonException) { return default; }
    }
}
