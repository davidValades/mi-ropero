using Wardrobe.Contracts;

namespace Wardrobe.Web.Offline;

public sealed record LocalChangeReview(Guid OperationId, SyncOperation Attempted, string Detail,
    string? BasePayloadJson, string? RemotePayloadJson, long RemoteVersion)
{
    public bool RemoteAbsenceConfirmed { get; init; }
}
