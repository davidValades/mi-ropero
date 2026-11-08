using Wardrobe.Domain;
using System.Text.Json.Serialization;

namespace Wardrobe.Contracts;

/// <summary>Reacción reversible a una combinación exacta, independiente de sus usos.</summary>
public sealed record OutfitPreferenceSnapshot(string Key, IReadOnlyList<string> ItemIds,
    OutfitPreferenceValue? Value, bool IsDeleted, long Version)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsSuperLike { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SuperLikeProtocol { get; init; }
    public int PreferenceProtocol { get; init; }
    public Guid? PreviousPreferenceOperationId { get; init; }
}

/// <summary>Catálogo privado completo, incluidos tombstones; no sustituye al cursor de sincronización.</summary>
public sealed record OutfitPreferenceCatalogSnapshot(long Revision, IReadOnlyList<OutfitPreferenceSnapshot> Preferences);
