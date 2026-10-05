using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed partial class SyncApplicationServiceTests
{
    private static readonly JsonSerializerOptions StyleJson = new(JsonSerializerDefaults.Web);
    private static SyncOperation StyleOperation(SyncHarness harness, int? style, long baseVersion = 0,
        int minutes = 0, string brand = "Inicial", bool camelCase = true)
    {
        var operation = SyncFixtures.GarmentOperation(harness.DeviceId, Guid.NewGuid(), baseVersion,
            harness.Clock.UtcNow.AddMinutes(minutes), brand);
        var snapshot = JsonSerializer.Deserialize<GarmentSnapshot>(operation.PayloadJson, StyleJson)!;
        var json = JsonSerializer.SerializeToNode(snapshot, camelCase ? StyleJson : new JsonSerializerOptions())!.AsObject();
        foreach (var name in json.Select(p => p.Key).Where(k => k.Equals("styleProfile", StringComparison.OrdinalIgnoreCase)).ToArray())
            json.Remove(name);
        if (style is not null) json[camelCase ? "styleProfile" : "StyleProfile"] = style.Value;
        return operation with { PayloadJson = json.ToJsonString() };
    }
    private static GarmentSnapshot StyleState(SyncHarness harness) =>
        JsonSerializer.Deserialize<GarmentSnapshot>(Assert.Single(harness.Db.EntityStates).PayloadJson, StyleJson)!;
    private static Task<IReadOnlyList<SyncOperationReceipt>> StylePush(SyncHarness harness, params SyncOperation[] operations) =>
        harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest(operations), CancellationToken.None);

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task LegacyUpsertPreservesStyleInStateAndPull(bool camelCase)
    {
        await using var harness = await SyncHarness.CreateAsync();
        await StylePush(harness, StyleOperation(harness, 3));
        var legacy = StyleOperation(harness, null, 1, 1, "Nueva marca", camelCase);
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await StylePush(harness, legacy)).Status);
        Assert.Equal(GarmentStyleProfile.SmartCasual, StyleState(harness).StyleProfile);
        Assert.Equal("Nueva marca", StyleState(harness).Brand);
        var pull = await harness.Service.PullAsync(harness.OwnerId, 0, CancellationToken.None);
        var effective = JsonSerializer.Deserialize<GarmentSnapshot>(pull.Changes.Last().PayloadJson, StyleJson)!;
        Assert.Equal(GarmentStyleProfile.SmartCasual, effective.StyleProfile);
        Assert.Equal(Assert.Single(harness.Db.EntityStates).PayloadJson, pull.Changes.Last().PayloadJson);
        Assert.Equal(legacy.PayloadJson, harness.Db.SyncOperations.Single(o => o.OperationId == legacy.OperationId).PayloadJson);
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task ExplicitUnknownClearsStyle(bool camelCase)
    {
        await using var harness = await SyncHarness.CreateAsync();
        await StylePush(harness, StyleOperation(harness, 3));
        await StylePush(harness, StyleOperation(harness, 0, 1, 1, camelCase: camelCase));
        Assert.Equal(GarmentStyleProfile.Unknown, StyleState(harness).StyleProfile);
    }

    [Fact]
    public async Task RepeatedLegacyReceiptDoesNotReapplyOrDuplicateHistory()
    {
        await using var harness = await SyncHarness.CreateAsync();
        await StylePush(harness, StyleOperation(harness, 3));
        var legacy = StyleOperation(harness, null, 0, 1);
        var first = Assert.Single(await StylePush(harness, legacy));
        var replay = Assert.Single(await StylePush(harness, legacy));
        Assert.Equal(first.ServerRevision, replay.ServerRevision);
        Assert.Equal(2, harness.Db.SyncRevisions.Count());
        Assert.Single(harness.Db.EntityHistory);
        Assert.Equal(GarmentStyleProfile.SmartCasual, StyleState(harness).StyleProfile);
        Assert.Equal(GarmentStyleProfile.SmartCasual,
            JsonSerializer.Deserialize<GarmentSnapshot>(harness.Db.EntityHistory.Single().PayloadJson, StyleJson)!.StyleProfile);
    }

    [Theory]
    [InlineData("99")] [InlineData("-1")] [InlineData("null")] [InlineData("duplicate")]
    public async Task InvalidStyleOperationCannotMutateProfile(string invalid)
    {
        await using var harness = await SyncHarness.CreateAsync();
        await StylePush(harness, StyleOperation(harness, 3));
        var incoming = StyleOperation(harness, 0, 1, 1);
        var json = JsonNode.Parse(incoming.PayloadJson)!.AsObject();
        json["styleProfile"] = invalid == "duplicate" ? JsonValue.Create(0) : JsonNode.Parse(invalid);
        incoming = incoming with { PayloadJson = invalid == "duplicate"
            ? json.ToJsonString()[..^1] + ",\"StyleProfile\":0}" : json.ToJsonString() };
        var receipt = Assert.Single(await StylePush(harness, incoming));
        Assert.Equal(SyncApplyStatus.Rejected, receipt.Status);
        Assert.Equal("invalid_payload", receipt.Detail);
        Assert.Equal(GarmentStyleProfile.SmartCasual, StyleState(harness).StyleProfile);
        Assert.Single(harness.Db.SyncRevisions);
        Assert.Empty(harness.Db.EntityHistory);
    }

    [Fact]
    public async Task LosingStyleOperationCannotMutateProfile()
    {
        await using var harness = await SyncHarness.CreateAsync();
        await StylePush(harness, StyleOperation(harness, 3, minutes: 2));
        var receipt = Assert.Single(await StylePush(harness, StyleOperation(harness, 0, minutes: 1)));
        Assert.Equal(SyncApplyStatus.Rejected, receipt.Status);
        Assert.Equal("conflict_lost", receipt.Detail);
        Assert.Equal(GarmentStyleProfile.SmartCasual, StyleState(harness).StyleProfile);
    }

    [Fact]
    public async Task ForeignStyleOperationCannotReadOrOverwriteExistingProfile()
    {
        await using var harness = await SyncHarness.CreateAsync();
        await StylePush(harness, StyleOperation(harness, 3));
        var owner = Guid.NewGuid(); var device = Guid.NewGuid();
        harness.Db.Owners.Add(new OwnerEntity { Id = owner, SingletonKey = 2, CreatedAtUtc = harness.Clock.UtcNow });
        harness.Db.Devices.Add(new DeviceEntity { Id = device, OwnerId = owner, Name = "Otro", CreatedAtUtc = harness.Clock.UtcNow });
        await harness.Db.SaveChangesAsync();
        var operation = StyleOperation(harness, null, 1, 1) with { DeviceId = device };
        var result = await harness.Service.PushAsync(owner, device, new SyncPushRequest([operation]), CancellationToken.None);
        Assert.Equal("entity_not_found", Assert.Single(result).Detail);
        Assert.Equal(GarmentStyleProfile.SmartCasual, StyleState(harness).StyleProfile);
        Assert.Empty((await harness.Service.PullAsync(owner, 0, CancellationToken.None)).Changes);
    }

    [Fact]
    public async Task LegacyDeleteAndRestoreKeepStyle()
    {
        await using var harness = await SyncHarness.CreateAsync();
        await StylePush(harness, StyleOperation(harness, 3));
        var deletion = StyleOperation(harness, null, 1, 1) with { Kind = SyncOperationKind.Delete };
        await StylePush(harness, deletion);
        Assert.True(Assert.Single(harness.Db.EntityStates).IsDeleted);
        Assert.Equal(GarmentStyleProfile.SmartCasual, StyleState(harness).StyleProfile);
        var restore = StyleOperation(harness, null, 2, 2) with { Kind = SyncOperationKind.Restore };
        Assert.Equal(SyncApplyStatus.Applied, Assert.Single(await StylePush(harness, restore)).Status);
        Assert.False(Assert.Single(harness.Db.EntityStates).IsDeleted);
        Assert.Equal(GarmentStyleProfile.SmartCasual, StyleState(harness).StyleProfile);
    }

    [Fact]
    public async Task OrderedLegacyBatchKeepsNewlyReviewedStyle()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var receipts = await StylePush(harness, StyleOperation(harness, 3), StyleOperation(harness, null, 0, 1, "Pendiente antiguo"));
        Assert.All(receipts, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.Equal(GarmentStyleProfile.SmartCasual, StyleState(harness).StyleProfile);
        Assert.Equal("Pendiente antiguo", StyleState(harness).Brand);
    }
}
