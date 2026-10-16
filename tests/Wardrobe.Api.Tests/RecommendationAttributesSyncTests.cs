using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class RecommendationAttributesSyncTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LegacyWriterCannotOmitOrReplaceCanonicalAttributes(bool omit)
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        var operation = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow);
        var attributes = OutfitStyleAttributes.Unknown with { Footwear = FootwearProfile.Minimalist };
        var payload = JsonSerializer.Deserialize<GarmentSnapshot>(operation.PayloadJson)! with { StyleAttributes = attributes };
        operation = operation with { PayloadJson = JsonSerializer.Serialize(payload) };
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([operation]) { RecommendationProtocol = 1 }, default);
        var node = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(payload with { Size = "41", StyleAttributes = OutfitStyleAttributes.Unknown }))!.AsObject();
        if (omit) node.Remove("StyleAttributes");
        var edit = operation with { OperationId = Guid.NewGuid(), BaseVersion = 1, PayloadJson = node.ToJsonString(), ClientChangedAtUtc = h.Clock.UtcNow.AddMinutes(1) };
        Assert.Equal(SyncApplyStatus.Applied, (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([edit]), default)).Single().Status);
        var stored = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson,
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(attributes, stored.StyleAttributes);
        Assert.Equal("41", stored.Size);
    }

    [Fact]
    public async Task NewWriterStaleVersionCannotUseFutureClockToOverwriteAttributes()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        var operation = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow);
        var payload = JsonSerializer.Deserialize<GarmentSnapshot>(operation.PayloadJson)! with {
            StyleAttributes = OutfitStyleAttributes.Unknown with { Footwear = FootwearProfile.Minimalist } };
        operation = operation with { PayloadJson = JsonSerializer.Serialize(payload) };
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([operation]) { RecommendationProtocol = 1 }, default);
        var stale = operation with { OperationId = Guid.NewGuid(), BaseVersion = 0, ClientChangedAtUtc = h.Clock.UtcNow.AddDays(100),
            PayloadJson = JsonSerializer.Serialize(payload with { StyleAttributes = null }) };
        var receipt = (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([stale]) { RecommendationProtocol = 1 }, default)).Single();
        Assert.Equal(SyncApplyStatus.Rejected, receipt.Status);
        Assert.Equal("conflict_lost", receipt.Detail);
        Assert.Equal(1, h.Db.EntityStates.Single().Version);
        Assert.Equal(payload.StyleAttributes, JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson)!.StyleAttributes);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task LegacyEditPreservesAttributesAndExplicitClearSetsUnknown(int protocol, bool clears)
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        var first = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow);
        var attributes = new OutfitStyleAttributes(FootwearProfile.Minimalist, GarmentPattern.Solid, PatternPresence.Subtle, GarmentFitProfile.Regular);
        var payload = JsonSerializer.Deserialize<GarmentSnapshot>(first.PayloadJson)! with { StyleAttributes = attributes };
        first = first with { PayloadJson = JsonSerializer.Serialize(payload) };
        var initial = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([first]) { RecommendationProtocol = 1 }, default);
        Assert.Equal(SyncApplyStatus.Applied, initial.Single().Status);
        var edit = first with { OperationId = Guid.NewGuid(), BaseVersion = 1, ClientChangedAtUtc = h.Clock.UtcNow.AddMinutes(1),
            PayloadJson = JsonSerializer.Serialize(payload with { StyleAttributes = null, Size = "41" }) };
        var receipt = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([edit]) { RecommendationProtocol = protocol }, default);
        Assert.Equal(SyncApplyStatus.Applied, receipt.Single().Status);
        var stored = JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson)!;
        Assert.Equal("41", stored.Size);
        Assert.Equal(clears ? null : attributes, stored.StyleAttributes);
    }

    [Fact]
    public async Task InvalidAttributeEnumIsRejected()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        var operation = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow);
        var payload = JsonSerializer.Deserialize<GarmentSnapshot>(operation.PayloadJson)! with {
            StyleAttributes = OutfitStyleAttributes.Unknown with { Footwear = (FootwearProfile)999 } };
        operation = operation with { PayloadJson = JsonSerializer.Serialize(payload) };
        var result = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([operation]) { RecommendationProtocol = 1 }, default);
        Assert.Equal(SyncApplyStatus.Rejected, result.Single().Status);
        Assert.Empty(h.Db.EntityStates);
    }
}
