using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Web.Offline;
using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class PartialLaundryReceiptsTests
{
    // Individually acknowledging a valid JSON subset would lose a member and poison replay.
    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("mixed")]
    [InlineData("different_rejections")]
    [InlineData("unknown_status")]
    [InlineData("invalid_revision")]
    public async Task MalformedHttpReceiptsPreserveSnapshotAndRetryIdenticalWholeGroup(string fault)
    {
        var store = await QueuedGroup();
        var before = store.RawJson;
        var original = (await store.ReadAsync(default)).Outbox.ToArray();
        using var handler = new ReceiptHandler(fault);
        using var http = new HttpClient(handler) { BaseAddress = new("https://receipts.invalid") };
        var client = new WebSyncClient(new HttpWardrobeApiClient(http), store);

        var failed = await client.SynchronizeWithReceiptsAsync(default);

        Assert.Equal(before, store.RawJson);
        Assert.Equal(SyncStatus.Failed, failed.Status);
        Assert.Empty(failed.Receipts);
        handler.Recover = true;
        var recovered = await client.SynchronizeWithReceiptsAsync(default);
        Assert.Equal(SyncStatus.Synchronized, recovered.Status);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
        Assert.Equal(2, handler.Batches.Count);
        Assert.All(handler.Batches, batch => Assert.Equal(original, batch));
    }

    // Direct store application must validate before any projection, cursor or review update.
    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("mixed")]
    [InlineData("different_rejections")]
    [InlineData("unknown_status")]
    [InlineData("invalid_revision")]
    public async Task DirectApplyRejectsMalformedReceiptsWithoutSavingAnything(string fault)
    {
        var store = await QueuedGroup();
        var current = await store.ReadAsync(default);
        var before = store.RawJson;
        var receipts = Faulty(current.Outbox, fault);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ApplyRemoteAsync(receipts, RemotePull(), default));
        Assert.Equal(before, store.RawJson);
    }

    [Theory]
    [InlineData(SyncApplyStatus.Applied, SyncApplyStatus.Applied)]
    [InlineData(SyncApplyStatus.AlreadyApplied, SyncApplyStatus.AlreadyApplied)]
    [InlineData(SyncApplyStatus.Applied, SyncApplyStatus.AlreadyApplied)]
    public async Task CompleteSuccessIncludingReplayAcknowledgesWholeGroup(SyncApplyStatus first, SyncApplyStatus second)
    {
        var store = await QueuedGroup();
        var current = await store.ReadAsync(default);
        var receipts = new[] { new SyncOperationReceipt(current.Outbox[0].OperationId, first, 1, null),
            new SyncOperationReceipt(current.Outbox[1].OperationId, second, 3, null) };
        await store.ApplyRemoteAsync(receipts.Reverse().ToArray(), new(4, []), default);
        Assert.Empty((await store.ReadAsync(default)).Outbox);
        Assert.Equal(4, (await store.ReadAsync(default)).Cursor);
    }

    [Fact]
    public async Task PullWithoutReceiptsKeepsUnsubmittedGroupAndOrdinaryAcknowledgementWorks()
    {
        var store = await QueuedGroup();
        var group = (await store.ReadAsync(default)).Outbox.ToArray();
        var ordinary = WebFixtures.SavedOutfitOperation();
        await store.EnqueueAsync(ordinary, default);
        await store.ApplyRemoteAsync([new(ordinary.OperationId, SyncApplyStatus.Applied, 1, null)], new(1, []), default);
        Assert.Equal(group, (await store.ReadAsync(default)).Outbox);
        await store.ApplyRemoteAsync([], new(2, []), default);
        Assert.Equal(group, (await store.ReadAsync(default)).Outbox);
        Assert.Equal(2, (await store.ReadAsync(default)).Cursor);
    }

    [Fact]
    public async Task GroupQueuedDuringPullRemainsWholeWhileSubmittedGroupIsAcknowledged()
    {
        var store = await QueuedGroup();
        var submittedIds = (await store.ReadAsync(default)).Outbox.Select(o => o.OperationId).ToHashSet();
        SyncOperation[] added = [];
        using var handler = new ReceiptHandler("unused")
        {
            Recover = true,
            BeforePull = async () =>
            {
                var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient().Offline(), store),
                    new TodayClock(), new FakeClientDateProvider());
                await state.LoadAsync(default);
                await state.RecordOutfitWearTodayAsync(["W004", "W007"], null, default);
                added = (await store.ReadAsync(default)).Outbox.Where(o => !submittedIds.Contains(o.OperationId)).ToArray();
            }
        };
        using var http = new HttpClient(handler) { BaseAddress = new("https://receipts.invalid") };
        var result = await new WebSyncClient(new HttpWardrobeApiClient(http), store).SynchronizeWithReceiptsAsync(default);
        Assert.Equal(2, added.Length);
        Assert.Equal(SyncStatus.PendingChanges, result.Status);
        Assert.Equal(added, (await store.ReadAsync(default)).Outbox);
    }

    private static async Task<FakeLocalWardrobeStore> QueuedGroup()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe(), default);
        var state = new PwaWardrobeState(store, new(new FakeWardrobeApiClient().Offline(), store), new TodayClock(), new FakeClientDateProvider());
        await state.LoadAsync(default);
        await state.RecordOutfitWearTodayAsync(["W001", "W002"], null, default);
        return store;
    }

    private static SyncPullResponse RemotePull() => new(10, [new(10, SyncEntityKind.Favorite, "remote-favorite",
        SyncOperationKind.Upsert, 1, DateTimeOffset.UtcNow,
        JsonSerializer.Serialize(new FavoriteSnapshot("remote-favorite", true, 1), JsonSerializerOptions.Web))]);

    private static SyncOperationReceipt[] Faulty(IReadOnlyList<SyncOperation> operations, string fault)
    {
        var a = new SyncOperationReceipt(operations[0].OperationId, SyncApplyStatus.Applied, 1, null);
        var b = new SyncOperationReceipt(operations[1].OperationId, SyncApplyStatus.Applied, 3, null);
        return fault switch
        {
            "missing" => [a],
            "empty" => [],
            "duplicate" => [a, b, a],
            "mixed" => [a, b with { Status = SyncApplyStatus.Rejected, ServerRevision = 0, Detail = "laundry_target_changed" }],
            "different_rejections" => [a with { Status = SyncApplyStatus.Rejected, ServerRevision = 0, Detail = "laundry_target_changed" },
                b with { Status = SyncApplyStatus.Rejected, ServerRevision = 0, Detail = "invalid_laundry_group" }],
            "unknown_status" => [a, b with { Status = (SyncApplyStatus)99 }],
            "invalid_revision" => [a, b with { ServerRevision = 0 }],
            _ => throw new ArgumentOutOfRangeException(nameof(fault))
        };
    }

    private sealed class ReceiptHandler(string fault) : HttpMessageHandler
    {
        public bool Recover { get; set; }
        public Func<Task>? BeforePull { get; init; }
        public List<SyncOperation[]> Batches { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            object response;
            if (request.RequestUri!.AbsolutePath == "/health") response = new SyncCapabilities(WearUndoProtocol: 1, OutfitLaundryProtocol: 2) { WearLookProtocol = 1 };
            else if (request.Method == HttpMethod.Post)
            {
                var push = (await request.Content!.ReadFromJsonAsync<SyncPushRequest>(ct))!;
                Batches.Add(push.Operations.ToArray());
                response = Recover ? push.Operations.Select((o, i) => new SyncOperationReceipt(o.OperationId,
                    SyncApplyStatus.AlreadyApplied, i * 2 + 1, null)).ToArray() : Faulty(push.Operations, fault);
            }
            else
            {
                if (BeforePull is not null) await BeforePull();
                response = RemotePull();
            }
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(response, response.GetType(), options: JsonSerializerOptions.Web) };
        }
    }
}
