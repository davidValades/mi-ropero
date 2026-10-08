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
