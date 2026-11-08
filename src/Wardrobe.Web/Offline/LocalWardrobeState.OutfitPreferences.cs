using Wardrobe.Contracts;
using Wardrobe.Domain;
using System.Collections.ObjectModel;
using System.Text.Json;

namespace Wardrobe.Web.Offline;

public sealed partial record LocalWardrobeState
{
    public int RecommendationProtocol { get; init; }
    public int SuperLikeProtocol { get; init; }
    public bool SuperLikeCatalogInitialized { get; init; }
    public Guid? RecommendationCapabilityDeviceId { get; init; }
    public IReadOnlyDictionary<string, OutfitPreferenceSnapshot> OutfitPreferences { get; init; } = new Dictionary<string, OutfitPreferenceSnapshot>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, OutfitPreferenceSnapshot> CanonicalOutfitPreferences { get; init; } = new Dictionary<string, OutfitPreferenceSnapshot>(StringComparer.Ordinal);
    public bool OutfitPreferencesInitialized { get; init; }
    public long OutfitPreferenceRevision { get; init; }
    public LocalWardrobeState WithOutfitPreferenceCatalog(OutfitPreferenceCatalogSnapshot catalog, bool refreshIntensity = false)
    {
        if (catalog.Revision < 0) throw new InvalidDataException("Revisión de preferencias no válida.");
        var merged = CopyPreferences(CanonicalOutfitPreferences);
        foreach (var value in catalog.Preferences) MergePreference(merged, value, refreshIntensity);
        var canonical = new ReadOnlyDictionary<string, OutfitPreferenceSnapshot>(CopyPreferences(merged));
        ProjectPendingPreferences(merged, Outbox);
        return this with { OutfitPreferences = new ReadOnlyDictionary<string, OutfitPreferenceSnapshot>(merged), CanonicalOutfitPreferences = canonical,
            OutfitPreferencesInitialized = true, SuperLikeCatalogInitialized = SuperLikeCatalogInitialized || refreshIntensity,
            OutfitPreferenceRevision = Math.Max(OutfitPreferenceRevision, catalog.Revision) };
    }

    private LocalWardrobeState ProjectOutfitPreferences(LocalWardrobeState original, IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull)
    {
        var merged = CopyPreferences(original.CanonicalOutfitPreferences);
        foreach (var change in pull.Changes.Where(c => c.EntityKind == SyncEntityKind.OutfitPreference).OrderBy(c => c.ServerRevision))
        {
            var value = JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(change.PayloadJson, Json) ?? throw new InvalidDataException("Falta la preferencia.");
            if (value.Key != change.EntityId || value.IsDeleted != (change.Kind == SyncOperationKind.Delete)) throw new InvalidDataException("La preferencia no coincide.");
            MergePreference(merged, value with { Version = change.EntityVersion });
        }
        var canonical = new ReadOnlyDictionary<string, OutfitPreferenceSnapshot>(CopyPreferences(merged));
        ProjectPendingPreferences(merged, Outbox);
        return this with { OutfitPreferences = new ReadOnlyDictionary<string, OutfitPreferenceSnapshot>(merged), CanonicalOutfitPreferences = canonical,
            OutfitPreferencesInitialized = original.OutfitPreferencesInitialized,
            OutfitPreferenceRevision = Math.Max(original.OutfitPreferenceRevision, pull.Changes.Where(c => c.EntityKind == SyncEntityKind.OutfitPreference)
                .Select(c => c.ServerRevision).DefaultIfEmpty(0).Max()) };
    }

    private static Dictionary<string, OutfitPreferenceSnapshot> CopyPreferences(IReadOnlyDictionary<string, OutfitPreferenceSnapshot>? source)
    {
        var copied = new Dictionary<string, OutfitPreferenceSnapshot>(StringComparer.Ordinal);
        foreach (var pair in source ?? new Dictionary<string, OutfitPreferenceSnapshot>())
        {
            if (pair.Key != pair.Value.Key) throw new InvalidDataException("La clave de preferencia no coincide.");
            MergePreference(copied, pair.Value);
        }
        return copied;
    }

    private static void MergePreference(IDictionary<string, OutfitPreferenceSnapshot> target, OutfitPreferenceSnapshot value, bool refreshIntensity = false)
    {
        if (value.ItemIds is null || value.ItemIds.Count is < 1 or > 12 || value.Version < 0 || OutfitPreferenceKey.Create(value.ItemIds) != value.Key ||
            (value.IsDeleted ? value.Value is not null : value.Value is null || !Enum.IsDefined(value.Value.Value)) ||
            value.IsSuperLike && (value.IsDeleted || value.Value != OutfitPreferenceValue.Like))
            throw new InvalidDataException("Preferencia no válida.");
        if (!target.TryGetValue(value.Key, out var current) || value.Version > current.Version)
            target[value.Key] = value with { ItemIds = Array.AsReadOnly(value.ItemIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()) };
        else if (refreshIntensity && value.Version == current.Version && value.Value == current.Value && value.IsDeleted == current.IsDeleted)
            target[value.Key] = current with { IsSuperLike = value.IsSuperLike };
    }

    private static void ProjectPendingPreferences(IDictionary<string, OutfitPreferenceSnapshot> target, IReadOnlyList<SyncOperation> outbox)
    {
        foreach (var operation in outbox.Where(o => o.EntityKind == SyncEntityKind.OutfitPreference))
        {
            var value = JsonSerializer.Deserialize<OutfitPreferenceSnapshot>(operation.PayloadJson, Json) ?? throw new InvalidDataException("Falta la reacción pendiente.");
            if (value.Key != operation.EntityId || value.Version != operation.BaseVersion) throw new InvalidDataException("Reacción pendiente no válida.");
            var validated = new Dictionary<string, OutfitPreferenceSnapshot>(); MergePreference(validated, value);
            target[value.Key] = validated[value.Key] with { Version = Math.Max(value.Version, target.TryGetValue(value.Key, out var current) ? current.Version : 0) };
        }
    }
}
