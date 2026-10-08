using Wardrobe.Contracts;

namespace Wardrobe.Api.Application;
public static class GarmentSyncValidation
{
    public static void ValidateGarment(GarmentSnapshot item, int currentYear)
    {
        if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Category) || item.Price < 0 ||
            item.PurchaseYear is { } year && (year < 1900 || year > currentYear + 1) ||
            item.PrimaryColor is { } color && !Enum.IsDefined(color) || !Enum.IsDefined(item.Condition) ||
            !Enum.IsDefined(item.Availability) || !Enum.IsDefined(item.SleeveLength) || !Enum.IsDefined(item.StyleProfile) ||
            item.Laundry is { IsValid: false } ||
            item.Photos is null || item.Photos.Any(p => p is null || !Enum.IsDefined(p.Role)))
            throw new ArgumentException("Los metadatos de la prenda no son válidos.");
    }
    public static void ValidateWearIdentity(SyncOperation operation, WearSnapshot wear)
    {
        if (string.IsNullOrWhiteSpace(wear.ItemId) || wear.Date == default ||
            operation.EntityId != $"{wear.ItemId}|{wear.Date:yyyy-MM-dd}" ||
            wear.IsDeleted != (operation.Kind == SyncOperationKind.Delete))
            throw new ArgumentException("El uso no coincide con su identidad o estado.");
    }

    public static void ValidateWearUndoIdentity(SyncOperation operation, WearUndoSnapshot undo)
    {
        if (operation.EntityKind != SyncEntityKind.Wear || operation.Kind != SyncOperationKind.UndoWear ||
            string.IsNullOrWhiteSpace(undo.ItemId) || undo.Date == default || undo.OriginalOperationId == Guid.Empty ||
            operation.EntityId != $"{undo.ItemId}|{undo.Date:yyyy-MM-dd}")
            throw new ArgumentException("Deshacer no coincide con su uso original.");
    }
}
