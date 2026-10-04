using System.Text.Json;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed partial class SyncApplicationServiceTests
{
    [Fact]
    public async Task FivePieceOutfitAndItsDeletionRoundTripWithoutGarmentMutations()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var snapshot = new OutfitSnapshot("O-five", "Capas", ["shirt", "sweater", "pants", "shoes", "coat"], false, 0);
        var upsert = new SyncOperation(Guid.NewGuid(), harness.DeviceId, SyncEntityKind.Outfit, snapshot.Id,
            SyncOperationKind.Upsert, 0, harness.Clock.UtcNow, JsonSerializer.Serialize(snapshot));
        var receipt = Assert.Single(await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new([upsert]), CancellationToken.None));
        Assert.Equal(SyncApplyStatus.Applied, receipt.Status);
        var pull = await harness.Service.PullAsync(harness.OwnerId, 0, CancellationToken.None);
        var saved = JsonSerializer.Deserialize<OutfitSnapshot>(Assert.Single(pull.Changes).PayloadJson)!;
        Assert.Equal(snapshot.ItemIds, saved.ItemIds);
        var delete = upsert with { OperationId = Guid.NewGuid(), Kind = SyncOperationKind.Delete, BaseVersion = saved.Version,
            ClientChangedAtUtc = upsert.ClientChangedAtUtc.AddSeconds(1), PayloadJson = JsonSerializer.Serialize(saved with { IsDeleted = true }) };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new([delete]), CancellationToken.None)).Status);
        var deletedPull = await harness.Service.PullAsync(harness.OwnerId, pull.Cursor, CancellationToken.None);
        var deleted = JsonSerializer.Deserialize<OutfitSnapshot>(Assert.Single(deletedPull.Changes).PayloadJson)!;
        Assert.True(deleted.IsDeleted);
        Assert.Equal(snapshot.ItemIds, deleted.ItemIds);
        Assert.All(harness.Db.EntityStates, entity => Assert.Equal(SyncEntityKind.Outfit, entity.EntityKind));
    }
}
