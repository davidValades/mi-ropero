using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class WearUndoSyncTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 6, 12, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task AcceptedSourceCanBeUndoneOnceAndPullRemainsLegacyCompatible()
    {
        await using var h = await SeedAsync();
        var source = Wear(h.DeviceId);
        var first = Assert.Single(await Push(h, source));
        var undo = Undo(h.DeviceId, source);
        var result = Assert.Single(await Push(h, undo));
        Assert.Equal(SyncApplyStatus.Applied, result.Status);
        Assert.True((await State(h)).IsDeleted);
        var change = Assert.Single((await h.Service.PullAsync(h.OwnerId, first.ServerRevision, default)).Changes);
        Assert.Equal(SyncOperationKind.Delete, change.Kind);
        var legacy = JsonSerializer.Deserialize<WearSnapshot>(change.PayloadJson, Json)!;
        Assert.True(legacy.IsDeleted);
        Assert.Equal(2, legacy.Version);
        Assert.Equal(new DateOnly(2026, 10, 6), legacy.Date);
        Assert.Equal((SyncOperationKind)3, (await h.Db.SyncOperations.SingleAsync(o => o.OperationId == undo.OperationId)).Kind);
        Assert.Equal(result, Assert.Single(await Push(h, undo)));
        Assert.Equal(2, (await State(h)).Version);
        Assert.Equal(3, await h.Db.SyncRevisions.CountAsync());
    }

    [Fact]
    public async Task LaterTimestampDoesNotAuthorizeDeletingRemoteRecreatedWear()
    {
        await using var h = await SeedAsync();
        var source = Wear(h.DeviceId);
        await Push(h, source);
        var deviceB = await AddDeviceAsync(h);
        await h.Service.PushAsync(h.OwnerId, deviceB, new([
            Wear(deviceB, kind: SyncOperationKind.Delete, version: 1, minute: 1),
            Wear(deviceB, version: 2, minute: 2)]), default);
        var result = Assert.Single(await Push(h, Undo(h.DeviceId, source) with { ClientChangedAtUtc = Now.AddDays(1) }));
        Assert.Equal(SyncApplyStatus.Rejected, result.Status);
        Assert.Equal("undo_target_changed", result.Detail);
        Assert.False((await State(h)).IsDeleted);
        Assert.Equal(3, (await State(h)).Version);
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("missing")]
    [InlineData("foreign")]
    [InlineData("garment")]
    [InlineData("delete")]
    [InlineData("other-wear")]
    public async Task OnlyAnAcceptedMatchingOwnedUpsertAuthorizesUndo(string badSource)
    {
        await using var h = await SeedAsync();
        var winner = Wear(h.DeviceId);
        await Push(h, winner);
        var reference = Guid.NewGuid();
        if (badSource == "rejected")
        {
            var rejected = Wear(h.DeviceId, minute: -1);
            Assert.Equal("conflict_lost", Assert.Single(await Push(h, rejected)).Detail);
            reference = rejected.OperationId;
        }
        else if (badSource != "missing")
        {
            var owner = badSource == "foreign" ? Guid.NewGuid() : h.OwnerId;
            h.Db.SyncOperations.Add(new SyncOperationEntity
            {
                OperationId = reference, OwnerId = owner, DeviceId = h.DeviceId,
                EntityKind = badSource == "garment" ? SyncEntityKind.Garment : SyncEntityKind.Wear,
                EntityId = badSource == "other-wear" ? "W002|2026-10-06" : winner.EntityId,
                Kind = badSource == "delete" ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
                Status = SyncApplyStatus.Applied, ServerRevision = 2, AcceptedAtUtc = Now, PayloadJson = winner.PayloadJson
            });
            await h.Db.SaveChangesAsync();
        }
        var result = Assert.Single(await Push(h, Undo(h.DeviceId, winner, reference)));
        Assert.Equal("undo_source_not_accepted", result.Detail);
        Assert.False((await State(h)).IsDeleted);
        Assert.Equal(1, (await State(h)).Version);
    }

    [Theory]
    [InlineData("{}", "W001|2026-10-06")]
    [InlineData("null", "W001|2026-10-06")]
    [InlineData("not-json", "W001|2026-10-06")]
    [InlineData("{\"itemId\":\"W001\",\"date\":\"2026-10-06\",\"originalOperationId\":\"00000000-0000-0000-0000-000000000000\"}", "W001|2026-10-06")]
    [InlineData("{\"itemId\":\"W001\",\"date\":\"2026-10-06\",\"originalOperationId\":\"11111111-1111-1111-1111-111111111111\"}", "W002|2026-10-06")]
    public async Task MalformedUndoCannotAlterWear(string payload, string entityId)
    {
        await using var h = await SeedAsync();
        var source = Wear(h.DeviceId);
        await Push(h, source);
        Assert.Equal("invalid_payload", Assert.Single(await Push(h, Undo(h.DeviceId, source) with { PayloadJson = payload, EntityId = entityId })).Detail);
        Assert.False((await State(h)).IsDeleted);
    }

    [Fact]
    public async Task UndoIsWearOnlyAndStillRequiresAnAuthorizedDevice()
    {
        await using var h = await SeedAsync();
        var source = Wear(h.DeviceId);
        await Push(h, source);
        Assert.Equal("invalid_operation", Assert.Single(await Push(h, Undo(h.DeviceId, source) with { EntityKind = SyncEntityKind.Garment })).Detail);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => h.Service.PushAsync(h.OwnerId, Guid.NewGuid(), new([Undo(h.DeviceId, source)]), default));
        Assert.False((await State(h)).IsDeleted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LaterLaundryOrGarmentDeletionDoesNotBlockUndoOfUnchangedOwnWear(bool deleted)
    {
        await using var h = await SeedAsync();
        var source = Wear(h.DeviceId);
        await Push(h, source);
        var change = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), 1, Now.AddMinutes(1));
        var garment = JsonSerializer.Deserialize<GarmentSnapshot>(change.PayloadJson)! with { Availability = Availability.Laundry };
        await Push(h, change with { Kind = deleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert, PayloadJson = JsonSerializer.Serialize(garment) });
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await Push(h, Undo(h.DeviceId, source))).Status);
        Assert.True((await State(h)).IsDeleted);
    }

    [Fact]
    public async Task OneChangedPieceDoesNotPreventOtherUndosAndIsPreserved()
    {
        await using var h = await SeedAsync("W001", "W002", "W003");
        var sources = new[] { Wear(h.DeviceId, "W001"), Wear(h.DeviceId, "W002"), Wear(h.DeviceId, "W003") };
        await Push(h, sources);
        await Push(h, Wear(h.DeviceId, "W002", version: 1, minute: 1));
        var result = await Push(h, sources.Select(s => Undo(h.DeviceId, s)).ToArray());
        Assert.Equal(new[] { SyncApplyStatus.Applied, SyncApplyStatus.Rejected, SyncApplyStatus.Applied }, result.Select(r => r.Status));
        Assert.Equal("undo_target_changed", result[1].Detail);
        Assert.Equal("W002|2026-10-06", Assert.Single(await h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.Wear && !s.IsDeleted).ToListAsync()).EntityId);
    }

    [Fact]
    public async Task UpsertUndoUpsertInOneBatchReloadsTrackedState()
    {
        await using var h = await SeedAsync();
        var source = Wear(h.DeviceId);
        var result = await Push(h, source, Undo(h.DeviceId, source), Wear(h.DeviceId, version: 2, minute: 3));
        Assert.All(result, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.False((await State(h)).IsDeleted);
        Assert.Equal(3, (await State(h)).Version);
    }

    private static async Task<GarmentSyncHarness> SeedAsync(params string[] ids)
    {
        var h = await GarmentSyncHarness.CreateAsync(Now);
        await Push(h, (ids.Length == 0 ? ["W001"] : ids).Select(id => SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: id)).ToArray());
        return h;
    }
    private static async Task<Guid> AddDeviceAsync(GarmentSyncHarness h)
    {
        var id = Guid.NewGuid();
        h.Db.Devices.Add(new DeviceEntity { Id = id, OwnerId = h.OwnerId, Name = "Segundo", CreatedAtUtc = Now });
        await h.Db.SaveChangesAsync(); return id;
    }
    private static Task<IReadOnlyList<SyncOperationReceipt>> Push(GarmentSyncHarness h, params SyncOperation[] operations) => h.Service.PushAsync(h.OwnerId, h.DeviceId, new(operations), default);
    private static Task<EntityStateEntity> State(GarmentSyncHarness h) => h.Db.EntityStates.SingleAsync(s => s.EntityKind == SyncEntityKind.Wear && s.EntityId == "W001|2026-10-06");
    private static SyncOperation Wear(Guid device, string item = "W001", SyncOperationKind kind = SyncOperationKind.Upsert, long version = 0, int minute = 0) =>
        new(Guid.NewGuid(), device, SyncEntityKind.Wear, item + "|2026-10-06", kind, version, Now.AddMinutes(minute),
            JsonSerializer.Serialize(new WearSnapshot(item, new(2026, 10, 6), kind == SyncOperationKind.Delete, version), Json));
    private static SyncOperation Undo(Guid device, SyncOperation source, Guid? reference = null) =>
        new(Guid.NewGuid(), device, SyncEntityKind.Wear, source.EntityId, (SyncOperationKind)3, 1, Now.AddMinutes(2),
            JsonSerializer.Serialize(new { itemId = source.EntityId.Split('|')[0], date = "2026-10-06", originalOperationId = reference ?? source.OperationId }, Json));
}
