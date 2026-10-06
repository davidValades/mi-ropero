namespace Wardrobe.Contracts;

public sealed record WearUndoSnapshot(string ItemId, DateOnly Date, Guid OriginalOperationId);
