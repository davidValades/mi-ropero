using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class OutfitPreferenceSyncTests
{
    [Fact]
    public async Task SameGarmentIdsRemainOwnerScoped()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        var garment = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([garment]), default);
        var like = Reaction(h, garment.EntityId, OutfitPreferenceValue.Like);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([like]) { RecommendationProtocol = 1 }, default);
        var otherOwner = Guid.NewGuid();
        var otherValue = new OutfitPreferenceSnapshot(like.EntityId, [garment.EntityId], OutfitPreferenceValue.Dislike, false, 7);
        h.Db.OutfitPreferences.Add(new() { OwnerId = otherOwner, Key = like.EntityId, Version = 7,
            PayloadJson = JsonSerializer.Serialize(otherValue) });
        await h.Db.SaveChangesAsync();
        Assert.Equal(OutfitPreferenceValue.Like, (await h.Service.GetOutfitPreferencesAsync(h.OwnerId, default)).Preferences.Single().Value);
        Assert.Equal(OutfitPreferenceValue.Dislike, (await h.Service.GetOutfitPreferencesAsync(otherOwner, default)).Preferences.Single().Value);
        var foreign = Reaction(h, "not-owned", OutfitPreferenceValue.Like);
        Assert.Equal("entity_not_found", (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([foreign]) { RecommendationProtocol = 1 }, default)).Single().Detail);
    }

    [Fact]
    public async Task ProtocolZeroCannotWriteReactionAndDeletedGarmentCannotGetNewReaction()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        var garment = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([garment]), default);
        var like = Reaction(h, garment.EntityId, OutfitPreferenceValue.Like);
        Assert.Equal("recommendation_protocol_required", (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([like]), default)).Single().Detail);
        like = like with { OperationId = Guid.NewGuid() };
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([like]) { RecommendationProtocol = 1 }, default);
        var deleted = garment with { OperationId = Guid.NewGuid(), BaseVersion = 1, Kind = SyncOperationKind.Delete };
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([deleted]), default);
        var change = Reaction(h, garment.EntityId, OutfitPreferenceValue.Dislike, 1);
        Assert.Equal("entity_not_found", (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([change]) { RecommendationProtocol = 1 }, default)).Single().Detail);
        Assert.False((await h.Service.GetOutfitPreferencesAsync(h.OwnerId, default)).Preferences.Single().IsDeleted);
        var remove = Reaction(h, garment.EntityId, null, 1);
        Assert.Equal(SyncApplyStatus.Applied, (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([remove]) { RecommendationProtocol = 1 }, default)).Single().Status);
    }

    private static SyncOperation Reaction(Fakes.GarmentSyncHarness h, string id, OutfitPreferenceValue? value, long version = 0)
    {
        var key = OutfitPreferenceKey.Create([id]);
        return new(Guid.NewGuid(), h.DeviceId, SyncEntityKind.OutfitPreference, key,
            value is null ? SyncOperationKind.Delete : SyncOperationKind.Upsert, version, h.Clock.UtcNow,
            JsonSerializer.Serialize(new OutfitPreferenceSnapshot(key, [id], value, value is null, version)));
    }

    [Fact]
    public async Task ReplayDoesNotResurrectRemovedPreference()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        var garment = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([garment]), default);
        var like = Reaction(h, garment.EntityId, OutfitPreferenceValue.Like);
        Assert.Equal(SyncApplyStatus.Applied, (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([like]) { RecommendationProtocol = 1 }, default)).Single().Status);
        var remove = Reaction(h, garment.EntityId, null, 1);
        Assert.Equal(SyncApplyStatus.Applied, (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([remove]) { RecommendationProtocol = 1 }, default)).Single().Status);
        var replay = (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([like]) { RecommendationProtocol = 1 }, default)).Single();
        Assert.Equal(SyncApplyStatus.Applied, replay.Status);
        Assert.Equal(2, h.Db.OutfitPreferences.Single().Version);
        Assert.Single(h.Db.SyncRevisions.Where(r => r.OperationId == like.OperationId));
        var catalog = await h.Service.GetOutfitPreferencesAsync(h.OwnerId, default);
        var removed = Assert.Single(catalog.Preferences);
        Assert.True(removed.IsDeleted); Assert.Null(removed.Value); Assert.Equal(2, removed.Version);
        Assert.Empty(h.Db.EntityStates.Where(s => s.EntityKind == SyncEntityKind.OutfitPreference));
    }

    [Fact]
    public async Task StaleReactionRequiresConflictReview()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        var garment = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([garment]), default);
        var like = Reaction(h, garment.EntityId, OutfitPreferenceValue.Like);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([like]) { RecommendationProtocol = 1 }, default);
        var stale = Reaction(h, garment.EntityId, OutfitPreferenceValue.Dislike) with { ClientChangedAtUtc = h.Clock.UtcNow.AddYears(1) };
        var receipt = (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([stale]) { RecommendationProtocol = 1 }, default)).Single();
        Assert.Equal(SyncApplyStatus.Rejected, receipt.Status); Assert.Equal("conflict_lost", receipt.Detail);
        Assert.Equal(OutfitPreferenceValue.Like, (await h.Service.GetOutfitPreferencesAsync(h.OwnerId, default)).Preferences.Single().Value);
    }

    [Fact]
    public async Task UpgradeBootstrapRecoversSkippedPreferences()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(DateTimeOffset.Parse("2026-10-15T10:00:00Z"));
        var garment = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), changedAt: h.Clock.UtcNow);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([garment]), default);
        var reaction = Reaction(h, garment.EntityId, OutfitPreferenceValue.Like);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([reaction]) { RecommendationProtocol = 1 }, default);
        var oldPull = await h.Service.PullAsync(h.OwnerId, 0, default);
        Assert.DoesNotContain(oldPull.Changes, c => c.EntityKind == SyncEntityKind.OutfitPreference);
        var catalog = await h.Service.GetOutfitPreferencesAsync(h.OwnerId, default);
        Assert.Single(catalog.Preferences); Assert.Equal(oldPull.Cursor, catalog.Revision);
        Assert.Empty((await h.Service.PullAsync(h.OwnerId, oldPull.Cursor, default, recommendationProtocol: 1)).Changes);
        Assert.Empty((await h.Service.GetOutfitPreferencesAsync(Guid.NewGuid(), default)).Preferences);
    }
}
