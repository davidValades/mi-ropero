using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Web.Offline;
using Xunit;

namespace Wardrobe.Web.Tests;

public class GarmentPendingSyncTests
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static SyncOperation Operation(LocalWardrobeState state, SyncEntityKind kind, string id, object payload,
        SyncOperationKind action = SyncOperationKind.Upsert, int seconds = 0) => new(Guid.NewGuid(), state.DeviceId!.Value,
        kind, id, action, 0, new DateTimeOffset(2026,10,5,10,0,0,TimeSpan.Zero).AddSeconds(seconds), JsonSerializer.Serialize(payload, Json));

    [Fact]
    public void PendingGarmentAndWearSurvivePull()
    {
        var state = WebFixtures.OutfitReadyWardrobe();
        var garment = state.Garments["W001"];
        var edit = Operation(state, SyncEntityKind.Garment, garment.Id, garment with { Size = "XL" });
        var use = Operation(state, SyncEntityKind.Wear, "W001|2026-10-05", new WearSnapshot("W001", new(2026,10,5), false, 0));
        var merged = LocalWardrobeState.ApplyRemote(state with { Outbox = [edit, use] }, [], new(2,
            [new(2, SyncEntityKind.Garment, garment.Id, SyncOperationKind.Upsert, 2, edit.ClientChangedAtUtc, JsonSerializer.Serialize(garment, Json))]));
        Assert.Equal("XL", merged.Garments[garment.Id].Size);
        Assert.Equal(2, merged.Garments[garment.Id].Version);
        Assert.Single(merged.WearHistory);
        Assert.Equal(2, merged.Outbox.Count);
    }

    [Fact]
    public async Task WearDeleteVersionSurvivesReload()
    {
        var state = WebFixtures.OutfitReadyWardrobe();
        var wear = new WearSnapshot("W001", new(2026,10,5), true, 4);
        var merged = LocalWardrobeState.ApplyRemote(state, [], new(4,
            [new(4, SyncEntityKind.Wear, "W001|2026-10-05", SyncOperationKind.Delete, 4, DateTimeOffset.UtcNow, JsonSerializer.Serialize(wear, Json))]));
        var storage = new Fakes.SerializedLocalStoreJavascript();
        await using (var first = new IndexedDbWardrobeStore(storage))
            await first.SaveSnapshotAsync(merged, CancellationToken.None);
        await using var reopened = new IndexedDbWardrobeStore(storage);
        var reloaded = await reopened.ReadAsync(CancellationToken.None);
        Assert.Empty(reloaded.WearHistory);
        Assert.Equal(4, reloaded.WearVersions["W001|2026-10-05"]);
    }
}
