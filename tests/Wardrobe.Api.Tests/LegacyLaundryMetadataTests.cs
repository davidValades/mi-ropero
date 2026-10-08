using System.Text.Json;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class LegacyLaundryMetadataTests
{
    [Theory]
    [InlineData(Availability.Available, false)]
    [InlineData(Availability.Repair, false)]
    [InlineData(Availability.Available, true)]
    public async Task MetadataFromTimedLaundryBaseCannotReviveLaundryAfterAnotherDeviceReconcilesExpiry(
        Availability remoteAvailability, bool includeHold)
    {
        await using var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        await OutfitLaundrySyncTests.Seed(h);
        Assert.All(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new(OutfitLaundrySyncTests.Group(h.DeviceId)), default), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        var baseline = OutfitLaundrySyncTests.Read(h, "W001");
        var otherDevice = await AddOtherDevice(h);

        h.Clock.Advance(TimeSpan.FromHours(96));
        await h.Service.PullAsync(h.OwnerId, 0, default);
        var reconciled = OutfitLaundrySyncTests.Read(h, "W001");
        Assert.Equal(Availability.Available, reconciled.Availability);
        Assert.Null(reconciled.Laundry);
        var remoteEdit = MetadataOperation(otherDevice, reconciled,
            reconciled with { Brand = "Remote metadata", Availability = remoteAvailability }, h.Clock.UtcNow);
        Assert.Equal(SyncApplyStatus.Applied,
            Assert.Single(await h.Service.PushAsync(h.OwnerId, otherDevice, new([remoteEdit]), default)).Status);

        var offlineEdit = MetadataOperation(h.DeviceId, baseline,
            baseline with { Brand = "Offline metadata" }, h.Clock.UtcNow.AddMinutes(1), includeHold);
        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([offlineEdit]), default));
        Assert.Equal(SyncApplyStatus.Applied, receipt.Status);
        h.Db.ChangeTracker.Clear();
        var saved = OutfitLaundrySyncTests.Read(h, "W001");
        Assert.Equal("Offline metadata", saved.Brand);
        Assert.Equal(remoteAvailability, saved.Availability);
        Assert.Null(saved.Laundry);
        var published = Assert.Single((await h.Service.PullAsync(h.OwnerId, receipt.ServerRevision - 1, default)).Changes);
        var snapshot = JsonSerializer.Deserialize<GarmentSnapshot>(published.PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal(remoteAvailability, snapshot.Availability);
        Assert.Null(snapshot.Laundry);
    }

    [Theory]
    [InlineData(Availability.Repair, false)]
    [InlineData(Availability.Retired, false)]
    [InlineData(Availability.Available, false)]
    [InlineData(Availability.Repair, true)]
    [InlineData(Availability.Retired, true)]
    public async Task DeliberateLegacyAvailabilityChangeFromTimedLaundryNeedsReview(
        Availability requestedAvailability, bool expired)
    {
        await using var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        await OutfitLaundrySyncTests.Seed(h);
        Assert.All(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new(OutfitLaundrySyncTests.Group(h.DeviceId)), default), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        var baseline = OutfitLaundrySyncTests.Read(h, "W001");
        if (expired)
        {
            h.Clock.Advance(TimeSpan.FromHours(96));
            await h.Service.PullAsync(h.OwnerId, 0, default);
        }
        var before = h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == "W001").PayloadJson;
        var revisionCount = h.Db.SyncRevisions.Count();
        var operation = MetadataOperation(h.DeviceId, baseline,
            baseline with { Availability = requestedAvailability, Brand = "Not silently accepted" }, h.Clock.UtcNow.AddMinutes(1));

        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([operation]), default));
        Assert.Equal(SyncApplyStatus.Rejected, receipt.Status);
        Assert.Contains("lavado", receipt.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("disponibilidad", receipt.Detail, StringComparison.OrdinalIgnoreCase);
        h.Db.ChangeTracker.Clear();
        Assert.Equal(before, h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == "W001").PayloadJson);
        Assert.Equal(revisionCount, h.Db.SyncRevisions.Count());
        var review = h.Db.SyncOperations.Single(o => o.OperationId == operation.OperationId);
        Assert.Equal(SyncApplyStatus.Rejected, review.Status);
        Assert.Equal(operation.PayloadJson, review.PayloadJson);
        Assert.Equal(receipt.Detail, review.Detail);
        Assert.Equal(receipt, Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([operation]), default)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task UnchangedAvailabilityMetadataRetainsActiveDeadline(bool includeHold, bool predatesHold)
    {
        await using var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        await OutfitLaundrySyncTests.Seed(h);
        var beforeHold = OutfitLaundrySyncTests.Read(h, "W001") with { Version = 1 };
        Assert.All(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new(OutfitLaundrySyncTests.Group(h.DeviceId)), default), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        var held = OutfitLaundrySyncTests.Read(h, "W001");
        var baseline = predatesHold ? beforeHold : held;
        var operation = MetadataOperation(h.DeviceId, baseline,
            baseline with { Brand = "Legitimate metadata" }, h.Clock.UtcNow.AddMinutes(1), includeHold);

        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([operation]), default));
        Assert.Equal(SyncApplyStatus.Applied, receipt.Status);
        h.Db.ChangeTracker.Clear();
        var saved = OutfitLaundrySyncTests.Read(h, "W001");
        Assert.Equal("Legitimate metadata", saved.Brand);
        Assert.Equal(Availability.Laundry, saved.Availability);
        Assert.Equal(held.Laundry, saved.Laundry);
        Assert.Equal(new DateTimeOffset(2026, 10, 12, 12, 0, 0, TimeSpan.Zero), saved.Laundry!.AvailableAtUtc);

        h.Clock.Advance(TimeSpan.FromHours(96));
        await h.Service.PullAsync(h.OwnerId, 0, default);
        h.Db.ChangeTracker.Clear();
        var released = OutfitLaundrySyncTests.Read(h, "W001");
        Assert.Equal("Legitimate metadata", released.Brand);
        Assert.Equal(Availability.Available, released.Availability);
        Assert.Null(released.Laundry);
    }

    [Theory]
    [InlineData(Availability.Repair)]
    [InlineData(Availability.Retired)]
    public async Task DeliberateChangeAgainstPreHoldBaseCannotBypassHoldSafety(Availability requestedAvailability)
    {
        await using var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        await OutfitLaundrySyncTests.Seed(h);
        var baseline = OutfitLaundrySyncTests.Read(h, "W001") with { Version = 1 };
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(OutfitLaundrySyncTests.Group(h.DeviceId)), default);
        var held = h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == "W001").PayloadJson;
        var operation = MetadataOperation(h.DeviceId, baseline,
            baseline with { Availability = requestedAvailability }, h.Clock.UtcNow.AddMinutes(1));

        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([operation]), default));
        Assert.Equal(SyncApplyStatus.Rejected, receipt.Status);
        Assert.Contains("lavado", receipt.Detail, StringComparison.OrdinalIgnoreCase);
        h.Db.ChangeTracker.Clear();
        Assert.Equal(held, h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == "W001").PayloadJson);
    }

    [Theory]
    [InlineData(Availability.Repair, Availability.Repair)]
    [InlineData(Availability.Laundry, Availability.Repair)]
    [InlineData(Availability.Laundry, Availability.Retired)]
    public async Task OrdinaryManualAvailabilityWithoutTimedHoldStillAcceptsLegacyEdits(
        Availability originalAvailability, Availability requestedAvailability)
    {
        await using var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        var seed = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid());
        var initial = JsonSerializer.Deserialize<GarmentSnapshot>(seed.PayloadJson, JsonSerializerOptions.Web)!
            with { Availability = originalAvailability };
        seed = seed with { PayloadJson = JsonSerializer.Serialize(initial, JsonSerializerOptions.Web) };
        Assert.Equal(SyncApplyStatus.Applied,
            Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([seed]), default)).Status);
        var baseline = initial with { Version = 1 };
        var operation = MetadataOperation(h.DeviceId, baseline,
            baseline with { Brand = "Manual metadata", Availability = requestedAvailability }, h.Clock.UtcNow);

        Assert.Equal(SyncApplyStatus.Applied,
            Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([operation]), default)).Status);
        h.Clock.Advance(TimeSpan.FromHours(96));
        await h.Service.PullAsync(h.OwnerId, 0, default);
        h.Db.ChangeTracker.Clear();
        var saved = OutfitLaundrySyncTests.Read(h, "W001");
        Assert.Equal("Manual metadata", saved.Brand);
        Assert.Equal(requestedAvailability, saved.Availability);
        Assert.Null(saved.Laundry);
    }

    [Fact]
    public async Task UnchangedRepairInAcceptedBaseIsMetadataEvenWhenCurrentHasHold()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        var seed = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid());
        var repair = JsonSerializer.Deserialize<GarmentSnapshot>(seed.PayloadJson, JsonSerializerOptions.Web)!
            with { Availability = Availability.Repair, Version = 1 };
        seed = seed with { PayloadJson = JsonSerializer.Serialize(repair, JsonSerializerOptions.Web) };
        Assert.All(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([seed, SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: "W002")]), default),
            r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        var makeAvailable = MetadataOperation(h.DeviceId, repair,
            repair with { Availability = Availability.Available }, h.Clock.UtcNow);
        Assert.Equal(SyncApplyStatus.Applied,
            Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([makeAvailable]), default)).Status);
        var group = OutfitLaundrySyncTests.Group(h.DeviceId).Select(o =>
        {
            var payload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(o.PayloadJson, JsonSerializerOptions.Web)!;
            return payload.Wear.ItemId == "W001"
                ? o with { PayloadJson = JsonSerializer.Serialize(payload with { GarmentBaseVersion = 2 }, JsonSerializerOptions.Web) }
                : o;
        }).ToArray();
        Assert.All(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(group), default),
            r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        var held = OutfitLaundrySyncTests.Read(h, "W001");
        var metadata = MetadataOperation(h.DeviceId, repair,
            repair with { Brand = "Old repair metadata" }, h.Clock.UtcNow.AddMinutes(1));

        Assert.Equal(SyncApplyStatus.Applied,
            Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([metadata]), default)).Status);
        h.Db.ChangeTracker.Clear();
        var saved = OutfitLaundrySyncTests.Read(h, "W001");
        Assert.Equal("Old repair metadata", saved.Brand);
        Assert.Equal(Availability.Laundry, saved.Availability);
        Assert.Equal(held.Laundry, saved.Laundry);
    }

    private static SyncOperation MetadataOperation(Guid device, GarmentSnapshot baseline,
        GarmentSnapshot incoming, DateTimeOffset changedAt, bool includeHold = false)
    {
        var payload = JsonSerializer.SerializeToNode(incoming, JsonSerializerOptions.Web)!.AsObject();
        if (!includeHold)
        {
            Assert.True(payload.Remove("laundry"));
            Assert.False(payload.ContainsKey("laundry"));
        }
        return new(Guid.NewGuid(), device, SyncEntityKind.Garment, incoming.Id,
            SyncOperationKind.Upsert, baseline.Version, changedAt, payload.ToJsonString());
    }

    private static async Task<Guid> AddOtherDevice(GarmentSyncHarness h)
    {
        var device = Guid.NewGuid();
        h.Db.Devices.Add(new DeviceEntity
        {
            Id = device, OwnerId = h.OwnerId, Name = "Another device", CreatedAtUtc = h.Clock.UtcNow
        });
        await h.Db.SaveChangesAsync();
        return device;
    }
}
