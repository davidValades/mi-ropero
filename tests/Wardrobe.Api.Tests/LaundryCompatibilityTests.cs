using System.Text.Json;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class LaundryCompatibilityTests
{
    [Fact]
    public async Task ChangedReleasePayloadCannotReuseAnAcceptedReceipt()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        await OutfitLaundrySyncTests.Seed(h);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(OutfitLaundrySyncTests.Group(h.DeviceId)), default);
        var garment = OutfitLaundrySyncTests.Read(h, "W001");
        var operation = new SyncOperation(Guid.NewGuid(), h.DeviceId, SyncEntityKind.Garment, "W001",
            SyncOperationKind.SetLaundryAvailability, 2, OutfitLaundrySyncTests.Now,
            JsonSerializer.Serialize(new SetLaundryAvailabilitySnapshot("W001", garment.Laundry!.Id, Availability.Available), JsonSerializerOptions.Web));
        var first = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([operation]), default);
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(first).Status);
        var altered = operation with { PayloadJson = JsonSerializer.Serialize(new SetLaundryAvailabilitySnapshot("W001", null, Availability.Repair), JsonSerializerOptions.Web) };
        var replay = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([altered]), default);
        Assert.Equal(SyncApplyStatus.Rejected, Assert.Single(replay).Status);
        Assert.Equal(Availability.Available, OutfitLaundrySyncTests.Read(h, "W001").Availability);
        Assert.Equal(2, h.Db.EntityStates.Count(s => s.EntityKind == SyncEntityKind.Wear && !s.IsDeleted));
    }

    [Fact]
    public async Task WrongHoldCannotBeReleased()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        await OutfitLaundrySyncTests.Seed(h);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(OutfitLaundrySyncTests.Group(h.DeviceId)), default);
        var original = OutfitLaundrySyncTests.Read(h, "W001").Laundry;
        var op = new SyncOperation(Guid.NewGuid(), h.DeviceId, SyncEntityKind.Garment, "W001",
            SyncOperationKind.SetLaundryAvailability, 2, OutfitLaundrySyncTests.Now,
            JsonSerializer.Serialize(new SetLaundryAvailabilitySnapshot("W001", Guid.NewGuid(), Availability.Available), JsonSerializerOptions.Web));
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([op]), default);
        Assert.Equal(SyncApplyStatus.Rejected, Assert.Single(result).Status);
        Assert.Equal(original, OutfitLaundrySyncTests.Read(h, "W001").Laundry);
    }

    [Fact]
    public async Task OldMetadataCannotClearHold()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        await OutfitLaundrySyncTests.Seed(h);
        var state = h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == "W001");
        var original = new LaundryHold(Guid.NewGuid(), Guid.Empty, OutfitLaundrySyncTests.Now, OutfitLaundrySyncTests.Now.AddHours(96));
        original = original with { SourceWearOperationId = original.Id };
        state.PayloadJson = JsonSerializer.Serialize(OutfitLaundrySyncTests.Read(h, "W001") with { Availability = Availability.Laundry, Laundry = original }, JsonSerializerOptions.Web);
        await h.Db.SaveChangesAsync();
        var op = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), 1, brand: "Updated");
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([op]), default);
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(result).Status);
        var saved = OutfitLaundrySyncTests.Read(h, "W001");
        Assert.Equal("Updated", saved.Brand);
        Assert.Equal(Availability.Laundry, saved.Availability);
        Assert.Equal(original, saved.Laundry);
    }
}
