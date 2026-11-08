using System.Text.Json;
using System.Text.Json.Nodes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Api.Tests.Fakes;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class DiscoverPreferenceSyncTests
{
    [Fact]
    public async Task ConditionalUndoCannotDeleteAWinningVoteWhenItsOwnVoteWasRejected()
    {
        await using var h = await Seed();
        var winner = Vote(h, OutfitPreferenceValue.Dislike);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([winner]) { RecommendationProtocol = 2 }, default);
        var loser = Vote(h, OutfitPreferenceValue.Like);
        var undo = Vote(h, null, 1, loser.OperationId);
        var receipts = await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([loser, undo]) { RecommendationProtocol = 2 }, default);
        Assert.All(receipts, r => Assert.Equal(SyncApplyStatus.Rejected, r.Status));
        Assert.Equal("preference_dependency_changed", receipts[1].Detail);
        var stored = Assert.Single((await h.Service.GetOutfitPreferencesAsync(h.OwnerId, default)).Preferences);
        Assert.Equal(OutfitPreferenceValue.Dislike, stored.Value); Assert.False(stored.IsDeleted);
    }

    [Fact]
    public async Task VoteAndItsUndoApplyOnceAndReplayCannotChangeTheDependency()
    {
        await using var h = await Seed();
        var vote = Vote(h, OutfitPreferenceValue.Like);
        var undo = Vote(h, null, 1, vote.OperationId);
        var request = new SyncPushRequest([vote, undo]) { RecommendationProtocol = 2 };
        Assert.All(await h.Service.PushAsync(h.OwnerId, h.DeviceId, request, default), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.All(await h.Service.PushAsync(h.OwnerId, h.DeviceId, request, default), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        var stored = Assert.Single((await h.Service.GetOutfitPreferencesAsync(h.OwnerId, default)).Preferences);
        Assert.True(stored.IsDeleted); Assert.Equal(2, stored.Version);
        var changed = JsonNode.Parse(undo.PayloadJson)!;
        changed["previousPreferenceOperationId"] = Guid.NewGuid();
        var mismatch = undo with { PayloadJson = changed.ToJsonString() };
        var receipt = Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([mismatch]) { RecommendationProtocol = 2 }, default));
        Assert.Equal("preference_replay_mismatch", receipt.Detail);
    }

    [Fact]
    public async Task ConditionalVoteNeedsProtocolTwoAndLatestOperationOfSameCombination()
    {
        await using var h = await Seed();
        var vote = Vote(h, OutfitPreferenceValue.Like);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([vote]) { RecommendationProtocol = 2 }, default);
        var unsupported = Vote(h, null, 1, vote.OperationId);
        Assert.Equal("recommendation_protocol_required", Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([unsupported]) { RecommendationProtocol = 1 }, default)).Detail);
        var later = Vote(h, OutfitPreferenceValue.Dislike, 1);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([later]) { RecommendationProtocol = 2 }, default);
        var staleUndo = Vote(h, null, 2, vote.OperationId);
        Assert.Equal("preference_dependency_changed", Assert.Single(await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([staleUndo]) { RecommendationProtocol = 2 }, default)).Detail);
        Assert.Equal(OutfitPreferenceValue.Dislike, Assert.Single((await h.Service.GetOutfitPreferencesAsync(h.OwnerId, default)).Preferences).Value);
    }

    private static async Task<GarmentSyncHarness> Seed()
    {
        var h = await GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-11-08T12:00:00Z"));
        await h.Service.PushAsync(h.OwnerId, h.DeviceId,
            new([SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow)]), default);
        return h;
    }

    private static SyncOperation Vote(GarmentSyncHarness h, OutfitPreferenceValue? value, long version = 0, Guid? previous = null)
    {
        var id = h.Db.EntityStates.First(s => s.EntityKind == SyncEntityKind.Garment).EntityId;
        var key = OutfitPreferenceKey.Create([id]);
        var payload = JsonSerializer.SerializeToNode(new OutfitPreferenceSnapshot(key, [id], value, value is null, version), JsonSerializerOptions.Web)!;
        payload["preferenceProtocol"] = 2;
        payload["previousPreferenceOperationId"] = previous is null ? null : JsonValue.Create(previous.Value);
        return new(Guid.NewGuid(), h.DeviceId, SyncEntityKind.OutfitPreference, key,
            value is null ? SyncOperationKind.Delete : SyncOperationKind.Upsert, version, h.Clock.UtcNow, payload.ToJsonString());
    }
}
