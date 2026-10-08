namespace Wardrobe.Domain;

public sealed record LaundryHold(Guid Id, Guid SourceWearOperationId,
    DateTimeOffset StartedAtUtc, DateTimeOffset AvailableAtUtc)
{
    public bool IsValid => Id != Guid.Empty && SourceWearOperationId != Guid.Empty &&
        Id == SourceWearOperationId && StartedAtUtc.Offset == TimeSpan.Zero &&
        AvailableAtUtc.Offset == TimeSpan.Zero && AvailableAtUtc - StartedAtUtc == TimeSpan.FromHours(96);
}
