using Wardrobe.Domain;

namespace Wardrobe.Contracts;

/// <summary>Reacción reversible a una combinación exacta, independiente de sus usos.</summary>
public sealed record OutfitPreferenceSnapshot(string Key, IReadOnlyList<string> ItemIds,
    OutfitPreferenceValue? Value, bool IsDeleted, long Version);

/// <summary>Catálogo privado completo, incluidos tombstones; no sustituye al cursor de sincronización.</summary>
public sealed record OutfitPreferenceCatalogSnapshot(long Revision, IReadOnlyList<OutfitPreferenceSnapshot> Preferences);
