using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class WebUsageAcceptanceTests
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    [Fact]
    public async Task MetadataAfterPendingUseIsAcceptedByServerAndPreservesTimedHold()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var client = Client(host);
        var (store, state) = await Setup(host, client);
        await state.RecordWearTodayAsync("W001", true, default);
        var hold = state.Local.Garments["W001"].Laundry;
        var edit = GarmentEditorSession.Open(state.Local.Garments["W001"]);
        edit.Update(edit.Values with { Brand = "Editada después del uso" });
        await state.SaveGarmentAsync(edit, default);
        var queue = (await store.ReadAsync(default)).Outbox;
        await AcceptAndPull(client, store, queue);
        await state.LoadAsync(default);
        Assert.Empty(state.Local.ChangeReviews);
        Assert.Empty(state.Local.Outbox);
        Assert.Equal("Editada después del uso", state.Local.Garments["W001"].Brand);
        Assert.Equal(hold, state.Local.Garments["W001"].Laundry);
        Assert.Equal(3, state.Local.Garments["W001"].Version);
        Assert.Equal(TimeSpan.FromHours(96), hold!.AvailableAtUtc - hold.StartedAtUtc);
        Assert.Equal(WearLookPhase.Accepted, Assert.Single(state.GetWearLookEntries()).Phase);
    }

    [Fact]
    public async Task ThreeOfflineRecordUndoCyclesAreAcceptedAndReplayCreatesNoRevisions()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var client = Client(host);
        var (store, state) = await Setup(host, client);
        for (var cycle = 0; cycle < 3; cycle++)
        {
            await state.RecordWearTodayAsync("W001", true, default);
            var source = state.Local.Outbox.Last().OperationId;
            // Reopen from persisted data: no in-memory receipt is needed offline.
            state = new(store, new(new FakeWardrobeApiClient(), store));
            await state.RecordWearTodayAsync("W001", false, default);
            Assert.Equal(source, JsonSerializer.Deserialize<WearUndoSnapshot>(state.Local.Outbox.Last().PayloadJson, Json)!.OriginalOperationId);
            Assert.Empty(state.Local.WearHistory);
            Assert.Null(state.Local.Garments["W001"].Laundry);
        }
        var queue = state.Local.Outbox;
        Assert.Equal(new long[] { 0, 1, 2, 3, 4, 5 }, queue.Select(o => o.BaseVersion));
        await AcceptAndPull(client, store, queue);
        await state.LoadAsync(default);
        Assert.Empty(state.Local.Outbox);
        Assert.Empty(state.Local.WearHistory);
        Assert.Empty(state.GetWearLookEntries());
        Assert.Null(state.Local.Garments["W001"].Laundry);
        Assert.Equal(Availability.Available, state.Local.Garments["W001"].Availability);
        Assert.Equal(6, Assert.Single(state.Local.WearVersions).Value);
        var before = await Pull(client);
        var looks = before.Changes.Where(c => c.EntityKind == SyncEntityKind.WearLook).GroupBy(c => c.EntityId).ToArray();
        Assert.Equal(3, looks.Length);
        Assert.All(looks, g => { Assert.Equal(2, g.MaxBy(c => c.ServerRevision)!.EntityVersion); Assert.Equal(SyncOperationKind.Delete, g.MaxBy(c => c.ServerRevision)!.Kind); });
        var replay = await Push(client, queue);
        Assert.All(replay, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        Assert.Equal(before.Cursor, (await Pull(client)).Cursor);
    }

    [Fact]
    public async Task MetadataAfterAcceptedWearPendingUndoIsAcceptedByServer()
    {
        await using var host = await PublishedPwaHost.StartAsync();
        using var client = Client(host);
        var (store, state) = await Setup(host, client);
        await state.RecordWearTodayAsync("W001", true, default);
        await AcceptAndPull(client, store, state.Local.Outbox); await state.LoadAsync(default);
        await state.RecordWearTodayAsync("W001", false, default);
        var edit = GarmentEditorSession.Open(state.Local.Garments["W001"]);
        edit.Update(edit.Values with { Brand = "Editada después de deshacer" });
        await state.SaveGarmentAsync(edit, default);
        Assert.Equal(3, state.Local.Outbox.Last().BaseVersion);
        await AcceptAndPull(client, store, state.Local.Outbox); await state.LoadAsync(default);
        Assert.Equal(4, state.Local.Garments["W001"].Version);
        Assert.Equal("Editada después de deshacer", state.Local.Garments["W001"].Brand);
        Assert.Null(state.Local.Garments["W001"].Laundry);
        Assert.Empty(state.Local.Outbox); Assert.Empty(state.GetWearLookEntries());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ImportedNewUseWithoutSourceRefusesLegacyDelete(bool look, bool hold)
    {
        var day = DateOnly.FromDateTime(DateTime.Now);
        var catalog = WebFixtures.OutfitReadyWardrobe();
        var garments = catalog.Garments.ToDictionary();
        if (hold) garments["W001"] = garments["W001"] with { Availability = Availability.Laundry,
            Laundry = new(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(96)) };
        catalog = catalog with { Garments = garments, WearHistory = [new("W001", day, false, 1)],
            WearLooks = look ? [new(Guid.NewGuid(), day, ["W001"], null, null, 1, false)] : [] };
        var store = new FakeLocalWardrobeStore(); await store.SaveSnapshotAsync(catalog, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        var before = store.RawJson;
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RecordWearTodayAsync("W001", false, default));
        Assert.Equal(before, store.RawJson);
    }

    [Fact]
    public async Task TrulyLegacyUseStillAllowsDelete()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe() with { WearHistory = [new("W001", DateOnly.FromDateTime(DateTime.Now), false, 1)] }, default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        Assert.True((await state.RecordWearTodayAsync("W001", false, default)).Changed);
        Assert.Equal(SyncOperationKind.Delete, Assert.Single(state.Local.Outbox).Kind);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    public async Task ForeignRevisionCannotAuthorizeUndoOfPlannedSameDaySource(long remoteVersion)
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient(), store));
        await state.RecordWearTodayAsync("W001", true, default);
        await state.RecordWearTodayAsync("W001", false, default);
        var replacement = await state.RecordWearTodayAsync("W001", true, default);
        Assert.True(state.CanUndoWear("W001", replacement.Date));
        var source = state.Local.Outbox.Last();
        Assert.Equal(2, source.BaseVersion);
        var entityId = $"W001|{replacement.Date:yyyy-MM-dd}";
        await store.ApplyRemoteAsync([], new(1, [new(1, SyncEntityKind.Wear, entityId, SyncOperationKind.Upsert, remoteVersion,
            DateTimeOffset.UtcNow, JsonSerializer.Serialize(new WearSnapshot("W001", replacement.Date, false, remoteVersion), Json))]), default);
        await state.LoadAsync(default);
        Assert.False(state.CanUndoWear("W001", replacement.Date));
        var before = store.RawJson;
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.RecordWearTodayAsync("W001", false, default));
        Assert.Equal(before, store.RawJson);
        Assert.Equal(remoteVersion, state.Local.WearVersions[entityId]);
        Assert.Equal(remoteVersion, Assert.Single(state.Local.WearHistory).Version);
    }

    private static async Task<(FakeLocalWardrobeStore, PwaWardrobeState)> Setup(PublishedPwaHost host, HttpClient client)
    {
        var store = new FakeLocalWardrobeStore();
        var local = LocalWardrobeState.ApplyRemote(LocalWardrobeState.Empty with { DeviceId = host.DeviceId, IsOfflineEligible = true }, [], await Pull(client));
        await store.SaveSnapshotAsync(local, default);
        return (store, new(store, new(new FakeWardrobeApiClient(), store)));
    }
    private static HttpClient Client(PublishedPwaHost host)
    {
        var client = new HttpClient { BaseAddress = new(host.Url) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.SessionToken);
        return client;
    }
    private static async Task<SyncPullResponse> Pull(HttpClient client) => (await client.GetFromJsonAsync<SyncPullResponse>("/api/sync/pull?after=0", Json))!;
    private static async Task<SyncOperationReceipt[]> Push(HttpClient client, IReadOnlyList<SyncOperation> queue)
    {
        using var response = await client.PostAsJsonAsync("/api/sync/push", new SyncPushRequest(queue), Json);
        response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<SyncOperationReceipt[]>(Json))!;
    }
    private static async Task AcceptAndPull(HttpClient client, FakeLocalWardrobeStore store, IReadOnlyList<SyncOperation> queue)
    {
        var receipts = await Push(client, queue);
        Assert.Equal(queue.Count, receipts.Length);
        Assert.All(receipts, r => Assert.True(r.Status is SyncApplyStatus.Applied or SyncApplyStatus.AlreadyApplied, r.Detail));
        await store.ApplyRemoteAsync(receipts, await Pull(client), default);
    }
}
