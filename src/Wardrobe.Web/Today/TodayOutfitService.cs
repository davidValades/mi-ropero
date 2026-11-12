using System.Text.Json;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;

namespace Wardrobe.Web.Today;

public sealed class TodayOutfitService(TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Wardrobe.Today.TodayOutfitService _shared = new();
    private readonly Dictionary<string, Wardrobe.Today.TodayOutfitBatch> _completed = new(StringComparer.Ordinal);
    private readonly Queue<string> _order = new();
    private Guid? _owner;
    private long _epoch;
    public void ResetForSignOut()
    { _completed.Clear(); _order.Clear(); _owner = null; ++_epoch; }
    public string InputKey(LocalWardrobeState catalog, TodayClimateContext climate, DateOnly day, OutfitOccasion occasion,
        IReadOnlyList<string>? fixedItemIds = null)
        => Key(Input(catalog, day), climate, day, occasion, _clock.GetUtcNow(), fixedItemIds);
    private static string Key(Wardrobe.Today.TodayCatalogInput input, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion, DateTimeOffset now, IReadOnlyList<string>? fixedItemIds) => JsonSerializer.Serialize(new
        {
            input.ProfileId, input.Fingerprint, day, climate, occasion,
            FixedItems = (fixedItemIds ?? []).Order(StringComparer.Ordinal).ToArray(),
            // Automatic laundry expiry changes eligibility even if no stored row changes.
            Availability = input.Garments.Select(g => LaundryPolicy.EffectiveAvailability(g.Availability, g.Laundry, now))
        });
    public async Task<Wardrobe.Today.TodayOutfitBatch> GenerateBatchAsync(LocalWardrobeState catalog, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion, CancellationToken ct, IReadOnlyList<string>? fixedItemIds = null)
    {
        ct.ThrowIfCancellationRequested();
        var input = Input(catalog, day); var now = _clock.GetUtcNow();
        var reusable = catalog.IsOfflineEligible && input.ProfileId != Guid.Empty;
        if (!reusable || _owner != input.ProfileId) { ResetForSignOut(); _owner = reusable ? input.ProfileId : null; }
        var epoch = _epoch; var key = Key(input, climate, day, occasion, now, fixedItemIds);
        if (reusable && _completed.TryGetValue(key, out var previous)) return previous;
        var batch = await _shared.GenerateBatchAsync(input, climate, day, occasion, now, ct, fixedItemIds);
        ct.ThrowIfCancellationRequested();
        if (reusable && epoch == _epoch && _owner == input.ProfileId)
        {
            if (_completed.TryAdd(key, batch)) _order.Enqueue(key);
            while (_order.Count > 8) _completed.Remove(_order.Dequeue());
        }
        return batch;
    }
    public async Task<IReadOnlyList<TodayOutfitProposal>> GenerateAsync(LocalWardrobeState catalog, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion, CancellationToken ct) => (await GenerateBatchAsync(catalog, climate, day, occasion, ct)).Proposals;
    private Wardrobe.Today.TodayCatalogInput Input(LocalWardrobeState catalog, DateOnly day)
        => WebCatalogMapper.ToTodayCatalogInput(catalog, day, _clock.GetUtcNow());
    public IReadOnlyList<TodayOutfitProposal> Generate(LocalWardrobeState catalog, TodayClimateContext climate,
        DateOnly day, OutfitOccasion occasion) => _shared.Generate(Input(catalog, day), climate, day, occasion, _clock.GetUtcNow());
}
