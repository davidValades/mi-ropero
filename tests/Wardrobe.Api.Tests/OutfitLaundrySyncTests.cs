using System.Text.Json;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class OutfitLaundrySyncTests
{
    internal static readonly DateTimeOffset Now = new(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GroupRecordsAllUsesAndLaundryTogether()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await Seed(h);
        var ops = Group(h.DeviceId);
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(ops), default);
        Assert.All(result, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.Equal(2, h.Db.EntityStates.Count(s => s.EntityKind == SyncEntityKind.Wear && !s.IsDeleted));
        foreach (var op in ops)
        {
            var payload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(op.PayloadJson, JsonSerializerOptions.Web)!;
            var garment = Read(h, payload.Wear.ItemId);
            Assert.Equal(Availability.Laundry, garment.Availability);
            Assert.Equal(op.OperationId, garment.Laundry!.SourceWearOperationId);
            Assert.Equal(new DateTimeOffset(2026, 10, 12, 12, 0, 0, TimeSpan.Zero), garment.Laundry.AvailableAtUtc);
            var acceptedRevision = result.Single(x => x.OperationId == op.OperationId).ServerRevision;
            var revision = h.Db.SyncRevisions.Single(r => r.Revision == acceptedRevision);
            Assert.Equal(SyncEntityKind.Wear, revision.EntityKind);
            Assert.Equal(SyncOperationKind.Upsert, revision.Kind);
        }
    }

    [Fact]
    public async Task ExplicitNoHoldMemberRecordsWearWithoutChangingGarmentAvailability()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await Seed(h);
        var operations = Group(h.DeviceId).Select(operation =>
        {
            var payload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson, JsonSerializerOptions.Web)!;
            return payload.Wear.ItemId == "W002"
                ? operation with { PayloadJson = JsonSerializer.Serialize(payload with { AppliesTimedLaundryHold = false }, JsonSerializerOptions.Web) }
                : operation;
        }).ToArray();

        var results = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(operations), default);

        Assert.All(results, result => Assert.Equal(SyncApplyStatus.Applied, result.Status));
        Assert.Equal(Availability.Laundry, Read(h, "W001").Availability);
        Assert.Equal(Availability.Available, Read(h, "W002").Availability);
        Assert.Null(Read(h, "W002").Laundry);
        Assert.Equal(2, h.Db.EntityStates.Count(state => state.EntityKind == SyncEntityKind.Wear && !state.IsDeleted));
    }

    [Fact]
    public async Task OneUnavailableMemberRejectsWholeGroup()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await Seed(h);
        var state = h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == "W002");
        state.PayloadJson = JsonSerializer.Serialize(Read(h, "W002") with { Availability = Availability.Repair }, JsonSerializerOptions.Web);
        await h.Db.SaveChangesAsync();
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(Group(h.DeviceId)), default);
        Assert.All(result, r => Assert.Equal(SyncApplyStatus.Rejected, r.Status));
        Assert.Empty(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.Wear));
        Assert.Null(Read(h, "W001").Laundry);
    }

    [Fact]
    public async Task ReplayDoesNotExtendDeadline()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await Seed(h);
        var ops = Group(h.DeviceId);
        var first = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(ops), default);
        Assert.All(first, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        var count = h.Db.SyncRevisions.Count();
        h.Clock.Advance(TimeSpan.FromDays(1));
        var replay = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(ops), default);
        Assert.Equal(first.Select(r => r.ServerRevision), replay.Select(r => r.ServerRevision));
        Assert.Equal(count, h.Db.SyncRevisions.Count());
        Assert.Equal(Now.AddHours(96), Read(h, "W001").Laundry!.AvailableAtUtc);
    }

    [Fact]
    public async Task MissingOrAlteredManifestRejectsGroup()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await Seed(h);
        var ops = Group(h.DeviceId);
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([ops[0]]), default);
        Assert.Equal(SyncApplyStatus.Rejected, Assert.Single(result).Status);
        Assert.Empty(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.Wear));
        Assert.Null(Read(h, "W001").Laundry);
    }

    [Fact]
    public async Task ExpiryIsOwnerScopedAndIdempotent()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await Seed(h);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(Group(h.DeviceId)), default);
        h.Clock.Advance(TimeSpan.FromHours(96));
        var pull = await h.Service.PullAsync(h.OwnerId, 0, default);
        Assert.Equal(Availability.Available, Read(h, "W001").Availability);
        Assert.Null(Read(h, "W001").Laundry);
        var repeated = await h.Service.PullAsync(h.OwnerId, pull.Cursor, default);
        Assert.Empty(repeated.Changes);
    }

    internal static async Task Seed(GarmentSyncHarness h)
    {
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([
            SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: "W001"),
            SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: "W002")]), default);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UndoLaundrySourceReleasesOnlyItsOwnHold(bool newerHold)
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await Seed(h);
        var ops = Group(h.DeviceId);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(ops), default);
        var source = ops[0];
        var item = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(source.PayloadJson, JsonSerializerOptions.Web)!.Wear.ItemId;
        var before = Read(h, item);
        if (newerHold)
        {
            var id = Guid.NewGuid();
            before = before with { Laundry = new(id, id, Now.AddHours(1), Now.AddHours(97)) };
            h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == item).PayloadJson = JsonSerializer.Serialize(before, JsonSerializerOptions.Web);
            await h.Db.SaveChangesAsync();
        }
        var undo = new SyncOperation(Guid.NewGuid(), h.DeviceId, SyncEntityKind.Wear, source.EntityId, SyncOperationKind.UndoWear, 1, Now.AddMinutes(1),
            JsonSerializer.Serialize(new WearUndoSnapshot(item, new(2026, 10, 8), source.OperationId), JsonSerializerOptions.Web));
        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([undo]), default));
        Assert.Equal(SyncApplyStatus.Applied, receipt.Status);
        var after = Read(h, item);
        Assert.Equal(newerHold ? before.Laundry : null, after.Laundry);
        Assert.Equal(newerHold ? Availability.Laundry : Availability.Available, after.Availability);
        Assert.Equal(newerHold ? "laundry_preserved" : null, receipt.Detail);
        Assert.True(h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Wear && s.EntityId == source.EntityId).IsDeleted);
    }

    [Fact]
    public async Task InterleavedGroupCannotMoveAcrossAnOrdinaryOperation()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await Seed(h);
        var group = Group(h.DeviceId);
        var ordinary = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: "W003");
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([group[0], ordinary, group[1]]), default);
        Assert.Equal(SyncApplyStatus.Applied, result.Single(r => r.OperationId == ordinary.OperationId).Status);
        Assert.All(result.Where(r => r.OperationId != ordinary.OperationId), r => Assert.Equal("laundry_group_interleaved", r.Detail));
        Assert.Empty(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.Wear));
        Assert.Null(Read(h, "W001").Laundry);
    }

    [Fact]
    public async Task NewWearAfterExpiryUsesTheReconciledVersionWithoutAnExtraPull()
    {
        await using var h = await GarmentSyncHarness.CreateAsync(Now);
        await Seed(h);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(Group(h.DeviceId)), default);
        h.Clock.Advance(TimeSpan.FromHours(96));
        var nextStart = Now.AddHours(96);
        var next = Group(h.DeviceId).Select(o =>
        {
            var payload = JsonSerializer.Deserialize<WearWithLaundrySnapshot>(o.PayloadJson, JsonSerializerOptions.Web)!;
            return o with { EntityId = $"{payload.Wear.ItemId}|2026-10-12", ClientChangedAtUtc = nextStart,
                PayloadJson = JsonSerializer.Serialize(payload with {
                    Wear = payload.Wear with { Date = new(2026, 10, 12) }, GarmentBaseVersion = 3,
                    StartedAtUtc = nextStart, AvailableAtUtc = nextStart.AddHours(96) }, JsonSerializerOptions.Web) };
        }).ToArray();
        var receipts = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new(next), default);
        Assert.All(receipts, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.Equal(4, h.Db.EntityStates.Count(s => s.EntityKind == SyncEntityKind.Wear && !s.IsDeleted));
        Assert.Equal(4, Read(h, "W001").Version);
        Assert.Equal(Now.AddHours(192), Read(h, "W001").Laundry!.AvailableAtUtc);
    }

    internal static SyncOperation[] Group(Guid device)
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }.OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        var group = Guid.NewGuid();
        return ids.Select((id, index) =>
        {
            var item = $"W00{index + 1}";
            var wear = new WearSnapshot(item, new(2026, 10, 8), false, 0);
            return new SyncOperation(id, device, SyncEntityKind.Wear, $"{item}|2026-10-08", SyncOperationKind.WearWithLaundry, 0, Now,
                JsonSerializer.Serialize(new WearWithLaundrySnapshot(wear, group, ids, 1, Now, Now.AddHours(96)), JsonSerializerOptions.Web));
        }).ToArray();
    }

    internal static GarmentSnapshot Read(GarmentSyncHarness h, string id) =>
        JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == id).PayloadJson, JsonSerializerOptions.Web)!;
}
