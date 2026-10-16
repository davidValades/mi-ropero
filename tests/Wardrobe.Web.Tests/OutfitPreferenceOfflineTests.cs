using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitPreferenceOfflineTests
{
    [Fact]
    public void RejectedOptimisticEditRestoresCanonicalReactionAtSameVersion()
    {
        var key = OutfitPreferenceKey.Create(["W001"]);
        var local = new OutfitPreferenceSnapshot(key, ["W001"], OutfitPreferenceValue.Like, false, 2);
        var operation = new SyncOperation(Guid.NewGuid(), Guid.NewGuid(), SyncEntityKind.OutfitPreference, key,
            SyncOperationKind.Upsert, 2, DateTimeOffset.Parse("2026-10-16T10:00:00Z"), JsonSerializer.Serialize(local));
        var state = LocalWardrobeState.Empty with { Cursor = 20, DeviceId = operation.DeviceId, Outbox = [operation],
            OutfitPreferences = new Dictionary<string, OutfitPreferenceSnapshot> { [key] = local } };
        var remote = new SyncChange(20, SyncEntityKind.OutfitPreference, key, SyncOperationKind.Upsert, 2,
            operation.ClientChangedAtUtc, JsonSerializer.Serialize(local with { Value = OutfitPreferenceValue.Dislike }));
        var after = LocalWardrobeState.ApplyRemote(state, [new(operation.OperationId, SyncApplyStatus.Rejected, 0, "conflict_lost")],
            new(20, [remote]), authoritativeFullPull: true);
        Assert.Empty(after.Outbox); Assert.Single(after.ChangeReviews);
        Assert.Equal(OutfitPreferenceValue.Dislike, after.OutfitPreferences[key].Value);
    }

    [Fact]
    public async Task RealStoreSerializationKeepsPreferencesAndBootstrapFlag()
    {
        var javascript = new SerializedLocalStoreJavascript();
        await using var store = new IndexedDbWardrobeStore(javascript);
        var key = OutfitPreferenceKey.Create(["W001"]);
        var source = WebFixtures.OutfitReadyWardrobe().WithOutfitPreferenceCatalog(new(20,
            [new(key, ["W001"], OutfitPreferenceValue.Like, false, 3)]));
        await store.SaveSnapshotAsync(source, default);
        await using var reopened = new IndexedDbWardrobeStore(javascript);
        var saved = await reopened.ReadAsync(default);
        Assert.True(saved.OutfitPreferencesInitialized); Assert.Equal(20, saved.OutfitPreferenceRevision);
        Assert.Equal(OutfitPreferenceValue.Like, saved.CanonicalOutfitPreferences[key].Value);
        Assert.Equal(3, saved.OutfitPreferences[key].Version); Assert.Equal(OutfitPreferenceValue.Like, saved.OutfitPreferences[key].Value);
        Assert.Equal(source.Cursor, saved.Cursor);
    }

    [Fact]
    public async Task FailedLocalWriteDoesNotReportSuccessfulReaction()
    {
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store)); await state.LoadAsync(default);
        store.FailWrites = true;
        await Assert.ThrowsAsync<IOException>(() => state.SetOutfitPreferenceAsync(["W001"], OutfitPreferenceValue.Like, default));
        Assert.Empty(state.Local.OutfitPreferences); Assert.Empty(state.Local.Outbox);
        Assert.Empty((await store.ReadAsync(default)).OutfitPreferences);
    }

    [Fact]
    public async Task BootstrapRecoversSkippedReactionsBeforePullWithoutAdvancingCursor()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe() with { Cursor = 20 }, default);
        var key = OutfitPreferenceKey.Create(["W001"]); var fetched = false;
        var api = new ScriptedWardrobeApiClient {
            Capabilities = new(1, 2) { RecommendationProtocol = 1 },
            OnPreferences = _ => { fetched = true; return Task.FromResult(new OutfitPreferenceCatalogSnapshot(30,
                [new(key, ["W001"], OutfitPreferenceValue.Like, false, 2)])); },
            OnPull = async (cursor, _) => {
                Assert.True(fetched); Assert.Equal(20, cursor);
                Assert.True((await store.ReadAsync(default)).OutfitPreferencesInitialized);
                return new(cursor, []);
            }
        };
        Assert.Equal(SyncStatus.Synchronized, await new WebSyncClient(api, store).SynchronizeAsync(default));
        var saved = await store.ReadAsync(default);
        Assert.Equal(20, saved.Cursor); Assert.Equal(OutfitPreferenceValue.Like, saved.OutfitPreferences[key].Value);
    }

    [Fact]
    public async Task ReactingToDraftDoesNotSaveOrWearIt()
    {
        var store = new FakeLocalWardrobeStore();
        var before = WebFixtures.OutfitReadyWardrobe() with { Outfits = new Dictionary<string, OutfitSnapshot>() };
        await store.SaveSnapshotAsync(before, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        await state.LoadAsync(default);
        await state.SetOutfitPreferenceAsync(["W001", "W002", "W003"], OutfitPreferenceValue.Like, default);
        await state.SetOutfitPreferenceAsync(["W003", "W001", "W002"], OutfitPreferenceValue.Like, default);
        var saved = await store.ReadAsync(default);
        Assert.Empty(saved.Outfits); Assert.Empty(saved.WearHistory); Assert.Single(saved.Outbox);
        Assert.Equal(before.Garments, saved.Garments);
        Assert.Equal(OutfitPreferenceValue.Like, saved.OutfitPreferences.Single().Value.Value);
        await state.SetOutfitPreferenceAsync(["W001", "W002", "W003"], null, default);
        Assert.True(state.Local.OutfitPreferences.Single().Value.IsDeleted);
        Assert.Equal(2, state.Local.Outbox.Count);
    }

    [Fact]
    public void BootstrapDoesNotOverwritePendingReactionOrAdvanceCursor()
    {
        var key = OutfitPreferenceKey.Create(["W001"]);
        var local = new OutfitPreferenceSnapshot(key, ["W001"], OutfitPreferenceValue.Like, false, 0);
        var op = new SyncOperation(Guid.NewGuid(), Guid.NewGuid(), SyncEntityKind.OutfitPreference, key,
            SyncOperationKind.Upsert, 0, DateTimeOffset.Parse("2026-10-16T10:00:00Z"), JsonSerializer.Serialize(local));
        var before = LocalWardrobeState.Empty with { Cursor = 8, DeviceId = op.DeviceId, Outbox = [op] };
        var next = before.WithOutfitPreferenceCatalog(new(20, [local with { Value = OutfitPreferenceValue.Dislike, Version = 3 }]));
        Assert.Equal(8, next.Cursor); Assert.True(next.OutfitPreferencesInitialized);
        Assert.Equal(OutfitPreferenceValue.Like, next.OutfitPreferences[key].Value);
        Assert.Equal(op, Assert.Single(next.Outbox));
    }

    [Fact]
    public async Task UnsupportedServerRetainsPendingReaction()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default);
        var client = new WebSyncClient(new FakeWardrobeApiClient(), store);
        var state = new PwaWardrobeState(store, client); await state.LoadAsync(default);
        await state.SetOutfitPreferenceAsync(["W001"], OutfitPreferenceValue.Dislike, default);
        Assert.Equal(SyncStatus.CompatibilityRequired, await client.SynchronizeAsync(default));
        Assert.Single((await store.ReadAsync(default)).Outbox);
        await store.ClearForSignOutAsync(default);
        Assert.Empty((await store.ReadAsync(default)).OutfitPreferences);
    }
}
