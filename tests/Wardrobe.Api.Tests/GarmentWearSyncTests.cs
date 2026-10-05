using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Api.Tests.Fakes;
using Xunit;

namespace Wardrobe.Api.Tests;
public class GarmentWearSyncTests
{
    private static readonly DateTimeOffset Now = new(2026,10,5,22,30,0,TimeSpan.Zero);
    [Theory]
    [InlineData(6, SyncApplyStatus.Applied)]
    [InlineData(7, SyncApplyStatus.Rejected)]
    public async Task MadridTodayIsValidBeforeUtcMidnight(int day, SyncApplyStatus expected)
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([SyncFixtures.GarmentOperation(h.DeviceId)]), default);
        var op = Wear(h.DeviceId, day);
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([op]), default);
        Assert.Equal(expected, result.Single().Status);
        if (expected == SyncApplyStatus.Rejected) Assert.Equal("invalid_payload", result.Single().Detail);
    }
    [Fact]
    public async Task WearMustReferenceOwnedGarment()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([Wear(h.DeviceId, 6)]), default);
        Assert.Equal(SyncApplyStatus.Rejected, result.Single().Status); Assert.Equal("entity_not_found", result.Single().Detail);
    }
    [Fact]
    public async Task WrongWearEntityIdIsRejected()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([Wear(h.DeviceId, 6) with { EntityId = "W002|2026-10-06" }]), default);
        Assert.Equal("invalid_payload", result.Single().Detail);
    }
    [Fact]
    public async Task RepeatedWearOperationIsIdempotent()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([SyncFixtures.GarmentOperation(h.DeviceId)]), default);
        var request = new SyncPushRequest([Wear(h.DeviceId, 6)]);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, request, default);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, request, default);
        Assert.Single(h.Db.EntityStates.Where(e => e.EntityKind == SyncEntityKind.Wear)); Assert.Equal(2, h.Db.SyncOperations.Count());
    }
    private static SyncOperation Wear(Guid device, int day) => new(Guid.NewGuid(), device, SyncEntityKind.Wear,
        $"W001|2026-10-{day:00}", SyncOperationKind.Upsert, 0, Now,
        JsonSerializer.Serialize(new WearSnapshot("W001", new(2026,10,day), false, 0)));
}
