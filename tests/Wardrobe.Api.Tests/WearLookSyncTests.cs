using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class WearLookSyncTests
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task AcceptedGroupPullsOneOrderedImmutableLookAndExactReplayReturnsReceipts()
    {
        await using var h = await Create();
        var ops = Group(h.DeviceId);
        var look = Envelope(ops[0]).Look!;
        var receipts = await Push(h, ops);
        Assert.All(receipts, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        var change = Assert.Single((await h.Service.PullAsync(h.OwnerId, 0, default)).Changes, c => c.EntityKind == SyncEntityKind.WearLook);
        Assert.Equal(look.Id.ToString("D"), change.EntityId);
        var saved = JsonSerializer.Deserialize<WearLookSnapshot>(change.PayloadJson, Json)!;
        Assert.Equal(new[] { "W002", "W001" }, saved.ItemIds);
        Assert.Equal("Historical name", saved.SourceOutfitName);
        Assert.Equal("removed-outfit", saved.SourceOutfitId);
        Assert.Equal(look.Date, saved.Date);
        Assert.Equal(1, saved.Version);
        Assert.Equal(SyncOperationKind.Upsert, change.Kind);
        Assert.False(saved.IsDeleted);
        var count = h.Db.SyncRevisions.Count();
        Assert.Equal(receipts.Reverse(), await Push(h, ops.Reverse().ToArray()));
        Assert.Equal(count, h.Db.SyncRevisions.Count());
        Assert.Single(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.WearLook));
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("blank")]
    [InlineData("null-items")]
    [InlineData("too-many")]
    [InlineData("wrong-id")]
    [InlineData("wrong-date")]
    [InlineData("version")]
    [InlineData("deleted")]
    [InlineData("missing-new-member")]
    [InlineData("unknown")]
    [InlineData("unrecorded-selection")]
    [InlineData("missing-companion")]
    [InlineData("different-order")]
    [InlineData("different-source")]
    [InlineData("long-name")]
    [InlineData("long-source-id")]
    public async Task MalformedCompanionRejectsEntireGroupWithoutWearLaundryOrLook(string problem)
    {
        await using var h = await Create();
        var ops = Group(h.DeviceId);
        if (problem == "unrecorded-selection")
            await Push(h, [SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: "W003")]);
        for (var i = 0; i < ops.Length; i++)
        {
            var root = JsonNode.Parse(ops[i].PayloadJson)!;
            var look = root["look"]!;
            switch (problem)
            {
                case "empty": look["itemIds"] = new JsonArray(); break;
                case "duplicate": look["itemIds"] = new JsonArray("W001", "W001", "W002"); break;
                case "blank": look["itemIds"] = new JsonArray("W001", "W002", " "); break;
                case "null-items": look["itemIds"] = null; break;
                case "too-many": look["itemIds"] = new JsonArray(Enumerable.Range(0, 101).Select(n => (JsonNode?)JsonValue.Create($"W{n}")).ToArray()); break;
                case "wrong-id": look["id"] = Guid.Empty; break;
                case "wrong-date": look["date"] = "2026-10-09"; break;
                case "version": look["version"] = 1; break;
                case "deleted": look["isDeleted"] = true; break;
                case "missing-new-member": look["itemIds"] = new JsonArray("W001"); break;
                case "unknown": look["itemIds"] = new JsonArray("W001", "W002", "unknown"); break;
                case "unrecorded-selection": look["itemIds"] = new JsonArray("W001", "W002", "W003"); break;
                case "missing-companion": if (i == 1) root["look"] = null; break;
                case "different-order": if (i == 1) look["itemIds"] = new JsonArray("W001", "W002"); break;
                case "different-source": if (i == 1) look["sourceOutfitName"] = "Other"; break;
                case "long-name": look["sourceOutfitName"] = new string('x', 101); break;
                case "long-source-id": look["sourceOutfitId"] = new string('x', 201); break;
            }
            ops[i] = ops[i] with { PayloadJson = root.ToJsonString() };
        }
        var before = h.Db.SyncRevisions.Count();
        var result = await Push(h, ops);
        Assert.All(result, r => Assert.Equal(SyncApplyStatus.Rejected, r.Status));
        Assert.Equal(before, h.Db.SyncRevisions.Count());
        Assert.Empty(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.Wear || s.EntityKind == SyncEntityKind.WearLook));
        Assert.Null(OutfitLaundrySyncTests.Read(h, "W001").Laundry);
        Assert.Null(OutfitLaundrySyncTests.Read(h, "W002").Laundry);
        Assert.Equal(result, await Push(h, ops));
    }

    [Theory]
    [InlineData("future")]
    [InlineData("stale")]
    [InlineData("unknown-member")]
    public async Task InvalidWearGroupCannotCreateCompanion(string problem)
    {
        await using var h = await Create();
        var ops = Group(h.DeviceId);
        ops = ops.Select(op =>
        {
            var p = Envelope(op);
            if (problem == "future") p = p with { Wear = p.Wear with { Date = new(2026, 10, 9) }, Look = p.Look! with { Date = new(2026, 10, 9) } };
            if (problem == "stale") p = p with { GarmentBaseVersion = 0 };
            if (problem == "unknown-member") p = p with { Wear = p.Wear with { ItemId = p.Wear.ItemId + "missing" }, Look = new(p.GroupId, p.Wear.Date, ["W002missing", "W001missing"], null, null, 0, false) };
            return op with { EntityId = $"{p.Wear.ItemId}|{p.Wear.Date:yyyy-MM-dd}", PayloadJson = JsonSerializer.Serialize(p, Json) };
        }).ToArray();
        Assert.All(await Push(h, ops), r => Assert.Equal(SyncApplyStatus.Rejected, r.Status));
        Assert.Empty(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.WearLook || s.EntityKind == SyncEntityKind.Wear));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExtraSelectionRequiresOwnedActiveWearOnSameDay(bool valid)
    {
        await using var h = await Create();
        await Push(h, [SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: "W003")]);
        var date = valid ? new DateOnly(2026, 10, 8) : new DateOnly(2026, 10, 7);
        var wear = new SyncOperation(Guid.NewGuid(), h.DeviceId, SyncEntityKind.Wear, $"W003|{date:yyyy-MM-dd}", SyncOperationKind.Upsert, 0,
            OutfitLaundrySyncTests.Now, JsonSerializer.Serialize(new WearSnapshot("W003", date, false, 0), Json));
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await Push(h, [wear])).Status);
        var ops = Group(h.DeviceId, ["W003", "W002", "W001"]);
        Assert.All(await Push(h, ops), r => Assert.Equal(valid ? SyncApplyStatus.Applied : SyncApplyStatus.Rejected, r.Status));
        Assert.Equal(valid ? 1 : 0, h.Db.EntityStates.Count(s => s.EntityKind == SyncEntityKind.WearLook));
    }

    [Fact]
    public async Task LooklessLegacyGroupCreatesNoHistory()
    {
        await using var h = await Create();
        Assert.All(await Push(h, OutfitLaundrySyncTests.Group(h.DeviceId)), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.Empty(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.WearLook));
    }

    [Theory]
    [InlineData(SyncOperationKind.Upsert)]
    [InlineData(SyncOperationKind.Delete)]
    [InlineData(SyncOperationKind.Restore)]
    public async Task StandaloneLookWritesAreRejected(SyncOperationKind kind)
    {
        await using var h = await Create();
        var look = Envelope(Group(h.DeviceId)[0]).Look!;
        var op = new SyncOperation(Guid.NewGuid(), h.DeviceId, SyncEntityKind.WearLook, look.Id.ToString("D"), kind, 0,
            OutfitLaundrySyncTests.Now, JsonSerializer.Serialize(look, Json));
        Assert.Equal(SyncApplyStatus.Rejected, Assert.Single(await Push(h, [op])).Status);
        Assert.Empty(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.WearLook));
    }

    [Fact]
    public async Task ChangedReplayCannotMutateAcceptedLookOrReceipts()
    {
        await using var h = await Create();
        var ops = Group(h.DeviceId);
        var first = await Push(h, ops);
        var count = h.Db.SyncRevisions.Count();
        var changed = ops.Select(o => o with { PayloadJson = JsonSerializer.Serialize(Envelope(o) with { Look = Envelope(o).Look! with { SourceOutfitName = "Changed" } }, Json) }).ToArray();
        Assert.All(await Push(h, changed), r => Assert.Equal("laundry_replay_mismatch", r.Detail));
        Assert.Equal(first, await Push(h, ops));
        Assert.Equal(count, h.Db.SyncRevisions.Count());
        Assert.Equal("Historical name", ReadLook(h).SourceOutfitName);
    }

    [Fact]
    public async Task PartialUndoPreservesLookFullSourceUndoTombstonesAndReplayDoesNotDuplicate()
    {
        await using var h = await Create();
        var ops = Group(h.DeviceId);
        var originalReceipts = await Push(h, ops);
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await Push(h, [Undo(h.DeviceId, ops[0])])).Status);
        Assert.False(ReadLook(h).IsDeleted);
        var last = Undo(h.DeviceId, ops[1]);
        var receipt = await Push(h, [last]);
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(receipt).Status);
        Assert.True(ReadLook(h).IsDeleted);
        Assert.Equal(2, ReadLook(h).Version);
        var changes = (await h.Service.PullAsync(h.OwnerId, 0, default)).Changes.Where(c => c.EntityKind == SyncEntityKind.WearLook).ToArray();
        Assert.Equal(new[] { SyncOperationKind.Upsert, SyncOperationKind.Delete }, changes.Select(c => c.Kind));
        var count = h.Db.SyncRevisions.Count();
        Assert.Equal(receipt, await Push(h, [last]));
        Assert.Equal(originalReceipts, await Push(h, ops));
        Assert.True(ReadLook(h).IsDeleted);
        Assert.Equal(count, h.Db.SyncRevisions.Count());
    }

    [Fact]
    public async Task NewerReplacementPreservesOriginalAndReplacementLooks()
    {
        await using var h = await Create();
        var original = Group(h.DeviceId);
        await Push(h, original);
        await Push(h, [Undo(h.DeviceId, original[0])]);
        var source = Envelope(original[0]);
        var id = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var replacement = original[0] with { OperationId = id, BaseVersion = 2, PayloadJson = JsonSerializer.Serialize(source with {
            GroupId = groupId, GroupOperationIds = [id], GarmentBaseVersion = 3,
            Look = source.Look! with { Id = groupId, SourceOutfitName = "Replacement" } }, Json) };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await Push(h, [replacement])).Status);
        Assert.Equal("undo_target_changed", Assert.Single(await Push(h, [Undo(h.DeviceId, original[0])])).Detail);
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await Push(h, [Undo(h.DeviceId, original[1])])).Status);
        Assert.Equal(2, h.Db.EntityStates.Count(s => s.EntityKind == SyncEntityKind.WearLook && !s.IsDeleted));
        Assert.False(h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Wear && s.EntityId == original[0].EntityId).IsDeleted);
    }

    [Fact]
    public async Task FullNewMemberUndoLeavesPreviouslySelectedWearAndOlderLookIntact()
    {
        await using var h = await Create();
        var older = Group(h.DeviceId);
        await Push(h, older);
        var olderId = Envelope(older[0]).GroupId.ToString("D");
        await Push(h, [SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: "W003")]);
        var id = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var p = Envelope(older[0]) with { Wear = new("W003", new(2026, 10, 8), false, 0), GroupId = groupId, GroupOperationIds = [id],
            Look = new(groupId, new(2026, 10, 8), ["W001", "W003", "W002"], null, null, 0, false) };
        var newer = older[0] with { OperationId = id, EntityId = "W003|2026-10-08", PayloadJson = JsonSerializer.Serialize(p, Json) };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await Push(h, [newer])).Status);
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await Push(h, [Undo(h.DeviceId, newer)])).Status);
        Assert.True(h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.WearLook && s.EntityId == groupId.ToString("D")).IsDeleted);
        Assert.False(h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.WearLook && s.EntityId == olderId).IsDeleted);
        Assert.Equal(2, h.Db.EntityStates.Count(s => s.EntityKind == SyncEntityKind.Wear && !s.IsDeleted));
    }

    [Fact]
    public async Task ChangedSourceMemberCannotTurnSuccessfulUndoIntoPartialRejection()
    {
        await using var h = await Create();
        var ops = Group(h.DeviceId);
        await Push(h, ops);
        // An ordinary deletion is not a protected source undo, even though it leaves a tombstone.
        var wear = Envelope(ops[0]).Wear;
        var delete = ops[0] with { OperationId = Guid.NewGuid(), Kind = SyncOperationKind.Delete, BaseVersion = 1,
            PayloadJson = JsonSerializer.Serialize(wear with { IsDeleted = true, Version = 1 }, Json) };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await Push(h, [delete])).Status);
        var undo = Undo(h.DeviceId, ops[1]);
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await Push(h, [undo])).Status);
        Assert.True(h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.Wear && s.EntityId == ops[1].EntityId).IsDeleted);
        Assert.False(ReadLook(h).IsDeleted);
        var count = h.Db.SyncRevisions.Count();
        Assert.Equal("undo_target_changed", Assert.Single(await Push(h, [Undo(h.DeviceId, ops[0])])).Detail);
        Assert.Equal(count, h.Db.SyncRevisions.Count());
        Assert.False(ReadLook(h).IsDeleted);
    }

    [Fact]
    public async Task StandaloneLookCannotReplayAnAcceptedWearOperationId()
    {
        await using var h = await Create();
        var ops = Group(h.DeviceId);
        await Push(h, ops);
        var count = h.Db.SyncRevisions.Count();
        var look = Envelope(ops[0]).Look!;
        var forged = ops[0] with { EntityKind = SyncEntityKind.WearLook, Kind = SyncOperationKind.Upsert, EntityId = look.Id.ToString("D"),
            PayloadJson = JsonSerializer.Serialize(look, Json) };
        Assert.Equal(SyncApplyStatus.Rejected, Assert.Single(await Push(h, [forged])).Status);
        Assert.Equal(count, h.Db.SyncRevisions.Count());
        Assert.All(await Push(h, ops), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
    }

    [Fact]
    public async Task ReusingGroupIdentityRejectsNewWearAndKeepsOriginalLook()
    {
        await using var h = await Create();
        var ops = Group(h.DeviceId);
        await Push(h, ops);
        await Push(h, [SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: "W003")]);
        var id = Guid.NewGuid();
        var p = Envelope(ops[0]) with { Wear = new("W003", new(2026, 10, 8), false, 0), GroupOperationIds = [id] };
        p = p with { Look = new(p.GroupId, p.Wear.Date, ["W001", "W002", "W003"], null, "Overwritten", 0, false) };
        var forged = ops[0] with { OperationId = id, EntityId = "W003|2026-10-08", PayloadJson = JsonSerializer.Serialize(p, Json) };
        var before = h.Db.SyncRevisions.Count();
        Assert.Equal("wear_look_exists", Assert.Single(await Push(h, [forged])).Detail);
        Assert.Equal(before, h.Db.SyncRevisions.Count());
        Assert.Equal("Historical name", ReadLook(h).SourceOutfitName);
        Assert.Null(OutfitLaundrySyncTests.Read(h, "W003").Laundry);
    }

    [Theory]
    [InlineData("foreign-garment")]
    [InlineData("foreign-wear")]
    [InlineData("deleted-garment")]
    [InlineData("deleted-wear")]
    public async Task ExtraSelectionRejectsForeignOrDeletedOwnedState(string problem)
    {
        await using var h = await Create();
        await Push(h, [SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: "W003")]);
        var wear = new SyncOperation(Guid.NewGuid(), h.DeviceId, SyncEntityKind.Wear, "W003|2026-10-08", SyncOperationKind.Upsert, 0,
            OutfitLaundrySyncTests.Now, JsonSerializer.Serialize(new WearSnapshot("W003", new(2026, 10, 8), false, 0), Json));
        await Push(h, [wear]);
        var state = h.Db.EntityStates.Single(s => s.EntityKind == (problem.EndsWith("garment", StringComparison.Ordinal) ? SyncEntityKind.Garment : SyncEntityKind.Wear) &&
            s.EntityId == (problem.EndsWith("garment", StringComparison.Ordinal) ? "W003" : wear.EntityId));
        if (problem.StartsWith("foreign", StringComparison.Ordinal)) state.OwnerId = Guid.NewGuid();
        else state.IsDeleted = true;
        await h.Db.SaveChangesAsync();
        var before = h.Db.SyncRevisions.Count();
        Assert.All(await Push(h, Group(h.DeviceId, ["W003", "W002", "W001"])), r => Assert.Equal(SyncApplyStatus.Rejected, r.Status));
        Assert.Equal(before, h.Db.SyncRevisions.Count());
        Assert.Empty(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.WearLook));
        Assert.Null(OutfitLaundrySyncTests.Read(h, "W001").Laundry);
    }

    [Fact]
    public async Task OneBatchOfSourceUndosWritesOnlyOneLookTombstone()
    {
        await using var h = await Create();
        var ops = Group(h.DeviceId);
        await Push(h, ops);
        var undos = ops.Select(o => Undo(h.DeviceId, o)).Reverse().ToArray();
        Assert.All(await Push(h, undos), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.True(ReadLook(h).IsDeleted);
        Assert.Equal(2, h.Db.SyncRevisions.Count(r => r.EntityKind == SyncEntityKind.WearLook));
        Assert.All(new[] { "W001", "W002" }, id => Assert.Null(OutfitLaundrySyncTests.Read(h, id).Laundry));
    }

    [Fact]
    public async Task MaximumSelectionAndSourceTextLengthsAreAcceptedWithoutTrimming()
    {
        await using var h = await Create();
        var extra = Enumerable.Range(3, 98).Select(n => $"W{n:000}").ToArray();
        await Push(h, extra.Select(id => SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), garmentId: id)).ToArray());
        await Push(h, extra.Select(id => new SyncOperation(Guid.NewGuid(), h.DeviceId, SyncEntityKind.Wear, $"{id}|2026-10-08", SyncOperationKind.Upsert, 0,
            OutfitLaundrySyncTests.Now, JsonSerializer.Serialize(new WearSnapshot(id, new(2026, 10, 8), false, 0), Json))).ToArray());
        var selected = new[] { "W002", "W001" }.Concat(extra).ToArray();
        var name = new string('x', 98) + "  ";
        var sourceId = new string('y', 200);
        var ops = Group(h.DeviceId, selected).Select(o => o with { PayloadJson = JsonSerializer.Serialize(Envelope(o) with {
            Look = Envelope(o).Look! with { SourceOutfitId = sourceId, SourceOutfitName = name } }, Json) }).ToArray();
        Assert.All(await Push(h, ops), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.Equal(selected, ReadLook(h).ItemIds);
        Assert.Equal(name, ReadLook(h).SourceOutfitName);
        Assert.Equal(sourceId, ReadLook(h).SourceOutfitId);
    }

    [Fact]
    public async Task HealthAdvertisesCompanionAndExistingProtocols()
    {
        await using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        var health = await client.GetFromJsonAsync<JsonElement>("/health");
        Assert.Equal(1, health.GetProperty("wearLookProtocol").GetInt32());
        Assert.Equal(1, health.GetProperty("wearUndoProtocol").GetInt32());
        Assert.Equal(2, health.GetProperty("outfitLaundryProtocol").GetInt32());
    }

    private static async Task<GarmentSyncHarness> Create()
    {
        var h = await GarmentSyncHarness.CreateAsync(OutfitLaundrySyncTests.Now);
        await OutfitLaundrySyncTests.Seed(h);
        return h;
    }
    private static WearLookSnapshot ReadLook(GarmentSyncHarness h) => JsonSerializer.Deserialize<WearLookSnapshot>(h.Db.EntityStates.Single(s => s.EntityKind == SyncEntityKind.WearLook).PayloadJson, Json)!;
    private static WearWithLaundrySnapshot Envelope(SyncOperation op) => JsonSerializer.Deserialize<WearWithLaundrySnapshot>(op.PayloadJson, Json)!;
    private static SyncOperation[] Group(Guid device, string[]? selected = null) => OutfitLaundrySyncTests.Group(device).Select(o => {
        var p = Envelope(o);
        return o with { PayloadJson = JsonSerializer.Serialize(p with { Look = new(p.GroupId, p.Wear.Date, selected ?? ["W002", "W001"], "removed-outfit", "Historical name", 0, false) }, Json) };
    }).ToArray();
    private static Task<IReadOnlyList<SyncOperationReceipt>> Push(GarmentSyncHarness h, SyncOperation[] ops) => h.Service.PushAsync(h.OwnerId, h.DeviceId, new(ops), default);
    private static SyncOperation Undo(Guid device, SyncOperation source)
    {
        var wear = Envelope(source).Wear;
        return new(Guid.NewGuid(), device, SyncEntityKind.Wear, source.EntityId, SyncOperationKind.UndoWear, 1, OutfitLaundrySyncTests.Now.AddMinutes(1),
            JsonSerializer.Serialize(new WearUndoSnapshot(wear.ItemId, wear.Date, source.OperationId), Json));
    }
}
