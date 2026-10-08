using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.DesktopSync;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class PartialLaundryReceiptsTests
{
    private static readonly DateTimeOffset Started = new(2026, 10, 8, 8, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("duplicate")]
    [InlineData("mixed")]
    [InlineData("different_rejections")]
    [InlineData("unknown_status")]
    [InlineData("invalid_revision")]
    public async Task MalformedHttpReceiptsLeavePersistentWholeGroupIntactForReplay(string fault)
    {
        using var fixture = new Fixture();
        var before = fixture.Store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        var garments = new[] { "W001", "W002" }.Select(id => CatalogSnapshotMapper.ToGarment(fixture.Store.GetById(id)!, false, null, 1)).ToArray();
        using var handler = new ReceiptHandler(fault);
        using var http = new HttpClient(handler) { BaseAddress = new("https://receipts.invalid/") };
        var coordinator = new DesktopSyncCoordinator(fixture.Store, new CloudWardrobeClient(http, "test-token"),
            new LocalPhotoProvider(fixture.Root.FullName), new RemoteChangeApplier(fixture.Store), TimeProvider.System);

        await Assert.ThrowsAsync<InvalidDataException>(() => coordinator.SynchronizeAsync(default));

        var reopened = new WardrobeStore(fixture.Path);
        reopened.Initialize();
        Assert.Equal(before, reopened.GetPendingSyncOperations().Select(p => p.Operation));
        Assert.Equal(2, reopened.GetLocalSyncState().Cursor);
        Assert.Empty(reopened.GetSyncConflicts());
        Assert.All(garments, item => Assert.Equal(CatalogSnapshotMapper.Serialize(item),
            CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(reopened.GetById(item.Id)!, false, null, 1))));
        handler.Recover = true;
        var recovered = await coordinator.SynchronizeAsync(default);
        Assert.Equal(0, recovered.PendingCount);
        Assert.Empty(reopened.GetPendingSyncOperations());
        Assert.Equal(2, handler.Batches.Count);
        Assert.All(handler.Batches, batch => Assert.Equal(before, batch));
    }

    [Theory]
    [InlineData(SyncApplyStatus.Applied, SyncApplyStatus.Applied)]
    [InlineData(SyncApplyStatus.AlreadyApplied, SyncApplyStatus.AlreadyApplied)]
    [InlineData(SyncApplyStatus.Applied, SyncApplyStatus.AlreadyApplied)]
    public async Task CompleteSuccessIncludingReplayAcknowledgesWholeGroup(SyncApplyStatus first, SyncApplyStatus second)
    {
        using var fixture = new Fixture();
        using var handler = new ReceiptHandler("unused", first, second) { Recover = true };
        using var http = new HttpClient(handler) { BaseAddress = new("https://receipts.invalid/") };
        var coordinator = new DesktopSyncCoordinator(fixture.Store, new CloudWardrobeClient(http, "test-token"),
            new LocalPhotoProvider(fixture.Root.FullName), new RemoteChangeApplier(fixture.Store), TimeProvider.System);
        var result = await coordinator.SynchronizeAsync(default);
        Assert.Equal(0, result.PendingCount);
        Assert.Empty(result.RecoverableErrors);
    }

    [Fact]
    public async Task CompleteRejectionKeepsWholeGroupWithoutRenewingIndividualIds()
    {
        using var fixture = new Fixture();
        var before = fixture.Store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        using var handler = new ReceiptHandler("unused", SyncApplyStatus.Rejected, SyncApplyStatus.Rejected) { Recover = true };
        using var http = new HttpClient(handler) { BaseAddress = new("https://receipts.invalid/") };
        var coordinator = new DesktopSyncCoordinator(fixture.Store, new CloudWardrobeClient(http, "test-token"),
            new LocalPhotoProvider(fixture.Root.FullName), new RemoteChangeApplier(fixture.Store), TimeProvider.System);
        var result = await coordinator.SynchronizeAsync(default);
        Assert.Equal(2, result.PendingCount);
        Assert.Equal(before, fixture.Store.GetPendingSyncOperations().Select(p => p.Operation));
        Assert.Equal(new[] { "laundry_target_changed", "laundry_target_changed" }, result.RecoverableErrors);
        Assert.Single(handler.Batches);
    }

    private sealed class ReceiptHandler(string fault, SyncApplyStatus first = SyncApplyStatus.AlreadyApplied,
        SyncApplyStatus second = SyncApplyStatus.AlreadyApplied) : HttpMessageHandler
    {
        public bool Recover { get; set; }
        public List<SyncOperation[]> Batches { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            object response;
            if (request.RequestUri!.AbsolutePath == "/health") response = new SyncCapabilities(1, 1);
            else if (request.Method == HttpMethod.Post)
            {
                var push = (await request.Content!.ReadFromJsonAsync<SyncPushRequest>(ct))!;
                Batches.Add(push.Operations.ToArray());
                var a = new SyncOperationReceipt(push.Operations[0].OperationId, first, first == SyncApplyStatus.Rejected ? 0 : 3,
                    first == SyncApplyStatus.Rejected ? "laundry_target_changed" : null);
                var b = new SyncOperationReceipt(push.Operations[1].OperationId, second, second == SyncApplyStatus.Rejected ? 0 : 5,
                    second == SyncApplyStatus.Rejected ? "laundry_target_changed" : null);
                response = Recover ? new[] { b, a } : fault switch
                {
                    "missing" => [a],
                    "empty" => Array.Empty<SyncOperationReceipt>(),
                    "duplicate" => [a, b, a],
                    "mixed" => [a, b with { Status = SyncApplyStatus.Rejected, ServerRevision = 0, Detail = "laundry_target_changed" }],
                    "different_rejections" => [a with { Status = SyncApplyStatus.Rejected, ServerRevision = 0, Detail = "laundry_target_changed" },
                        b with { Status = SyncApplyStatus.Rejected, ServerRevision = 0, Detail = "invalid_laundry_group" }],
                    "unknown_status" => [a, b with { Status = (SyncApplyStatus)99 }],
                    "invalid_revision" => [a, b with { ServerRevision = 0 }],
                    _ => throw new ArgumentOutOfRangeException(nameof(fault))
                };
            }
            else response = new SyncPullResponse(10, [new(10, SyncEntityKind.Favorite, "remote-favorite", SyncOperationKind.Upsert, 1,
                Started, CatalogSnapshotMapper.Serialize(new FavoriteSnapshot("remote-favorite", true, 1)))]);
            return new(HttpStatusCode.OK) { Content = JsonContent.Create(response, response.GetType(), options: JsonSerializerOptions.Web) };
        }
    }

    private sealed class Fixture : IDisposable
    {
        public DirectoryInfo Root { get; } = Directory.CreateTempSubdirectory("wardrobe-partial-receipts-");
        public string Path { get; }
        public WardrobeStore Store { get; }
        public Fixture()
        {
            Path = System.IO.Path.Combine(Root.FullName, "wardrobe.db");
            Store = new(Path);
            Store.Initialize();
            var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }.OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
            var groupId = Guid.NewGuid();
            var device = Store.GetLocalSyncState().DeviceId;
            var changes = ids.Select((id, i) => {
                var snapshot = CatalogSnapshotMapper.ToGarment(ClothingItem.Create($"W00{i + 1}", "Camisa"), false, null, 1) with
                    { Availability = Availability.Laundry, Laundry = new(id, id, Started, Started.AddHours(96)) };
                return new SyncChange(i + 1, SyncEntityKind.Garment, snapshot.Id, SyncOperationKind.Upsert, 1, Started,
                    CatalogSnapshotMapper.Serialize(snapshot));
            }).ToArray();
            Store.ApplyRemoteSnapshot(new(2, changes));
            using var db = new SqliteConnection($"Data Source={Path};Pooling=False");
            db.Open();
            for (var i = 0; i < ids.Length; i++)
            {
                var payload = new WearWithLaundrySnapshot(new($"W00{i + 1}", new(2026, 10, 8), false, 0), groupId, ids,
                    0, Started, Started.AddHours(96));
                using var command = db.CreateCommand();
                command.CommandText = """
                    INSERT INTO sync_outbox(operation_id,entity_kind,entity_id,kind,base_version,client_changed_at,payload_json,
                        photo_paths_json,created_at,acknowledged_revision)
                    VALUES($op,3,$entity,4,0,$time,$payload,'[]',$time,NULL);
                    """;
                command.Parameters.AddWithValue("$op", ids[i].ToString("D"));
                command.Parameters.AddWithValue("$entity", $"W00{i + 1}|2026-10-08");
                command.Parameters.AddWithValue("$time", Started.ToString("O"));
                command.Parameters.AddWithValue("$payload", CatalogSnapshotMapper.Serialize(payload));
                command.ExecuteNonQuery();
            }
        }
        public void Dispose() { SqliteConnection.ClearAllPools(); Root.Delete(true); }
    }
}
