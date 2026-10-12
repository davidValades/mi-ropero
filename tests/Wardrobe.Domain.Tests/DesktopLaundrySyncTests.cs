using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.DesktopSync;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class DesktopLaundrySyncTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 8, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task DesktopGroupIsNotSplitAtBatchBoundary()
    {
        using var fixture = new Fixture();
        for (var index = 0; index < 99; index++)
            fixture.Enqueue(new(Guid.NewGuid(), fixture.Device, SyncEntityKind.Favorite, $"F{index}", SyncOperationKind.Upsert,
                0, Now.AddSeconds(index), JsonSerializer.Serialize(new FavoriteSnapshot($"F{index}", true, 0))), index);
        foreach (var operation in Group(fixture.Device)) fixture.Enqueue(operation, 100);
        var cloud = new Cloud();
        var result = await fixture.Coordinator(cloud).SynchronizeAsync(default);
        Assert.Equal(0, result.PendingCount);
        Assert.Equal(new[] { 99, 2 }, cloud.Batches.Select(b => b.Count));
        var group = cloud.Batches.Single(b => b.Any(o => o.Kind == SyncOperationKind.WearWithLaundry));
        Assert.Equal(2, group.Count);
    }

    [Fact]
    public async Task OversizedGroupRemainsPending()
    {
        using var fixture = new Fixture();
        var original = Group(fixture.Device, 1_100_000);
        foreach (var operation in original) fixture.Enqueue(operation, 0);
        var cloud = new Cloud();
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Coordinator(cloud).SynchronizeAsync(default));
        Assert.Empty(cloud.Batches);
        Assert.Equal(original.Select(o => o.OperationId).Order(), fixture.Store.GetPendingSyncOperations().Select(p => p.Operation.OperationId).Order());
    }

    [Fact]
    public void DesktopReadWriteKeepsRemoteHold()
    {
        using var fixture = new Fixture();
        var source = Guid.NewGuid();
        var item = ClothingItem.Create("W001", "Camisa");
        var snapshot = CatalogSnapshotMapper.ToGarment(item, false, null, 2) with {
            Availability = Availability.Laundry, Laundry = new(source, source, Now, Now.AddHours(96)) };
        fixture.Store.ApplyRemoteSnapshot(new(1, [new(1, SyncEntityKind.Garment, item.Id, SyncOperationKind.Upsert,
            2, Now, CatalogSnapshotMapper.Serialize(snapshot))]));
        var legacy = ClothingItem.Create(item.Id, "Camisa");
        legacy.Brand = "Metadatos corregidos";
        fixture.Store.Save(legacy);
        var saved = fixture.Store.GetById(item.Id)!;
        Assert.Equal(snapshot.Laundry, saved.Laundry);
        Assert.Equal(Availability.Laundry, saved.Availability);
        Assert.Equal("Metadatos corregidos", saved.Brand);
        var queued = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(fixture.Store.GetPendingSyncOperations().Single().Operation.PayloadJson);
        Assert.Equal(snapshot.Laundry, queued.Laundry);
    }

    [Fact]
    public void RejectedGroupNeverRenewsAnIndividualOperationId()
    {
        using var fixture = new Fixture();
        var group = Group(fixture.Device);
        foreach (var operation in group) fixture.Enqueue(operation, 0);
        Assert.Null(fixture.Store.RenewRejectedSyncOperation(new(group[0].OperationId, SyncApplyStatus.Rejected, 0, "invalid_operation")));
        Assert.Equal(group.Select(o => o.OperationId).Order(), fixture.Store.GetPendingSyncOperations().Select(p => p.Operation.OperationId).Order());
    }

    [Fact]
    public async Task OldServerKeepsLaundryPendingWithoutSendingIt()
    {
        using var fixture = new Fixture();
        foreach (var operation in Group(fixture.Device)) fixture.Enqueue(operation, 0);
        var cloud = new Cloud(0);
        var result = await fixture.Coordinator(cloud).SynchronizeAsync(default);
        Assert.Empty(cloud.Batches);
        Assert.Equal(2, result.PendingCount);
        Assert.Null(result.LastSuccessfulSyncAtUtc);
        Assert.NotEmpty(result.RecoverableErrors);
    }

    [Fact]
    public async Task AvailabilityTransitionDoesNotUploadOrParseGarmentPhotos()
    {
        using var fixture = new Fixture();
        var operation = new SyncOperation(Guid.NewGuid(), fixture.Device, SyncEntityKind.Garment, "W001",
            SyncOperationKind.SetLaundryAvailability, 1, Now,
            CatalogSnapshotMapper.Serialize(new SetLaundryAvailabilitySnapshot("W001", Guid.NewGuid(), Availability.Available)));
        var provider = new LocalPhotoProvider(Path.GetTempPath());
        var prepared = await provider.PrepareAsync(new(operation, []), default);
        Assert.Equal(operation, prepared.Operation);
        Assert.Empty(prepared.MediaUploads);
    }

    private static SyncOperation[] Group(Guid device, int padding = 0)
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }.Order().ToArray();
        var groupId = Guid.NewGuid();
        return ids.Select((id, index) => {
            var payload = new WearWithLaundrySnapshot(new($"W00{index + 1}", new(2026, 10, 8), false, 0), groupId, ids,
                0, Now, Now.AddHours(96));
            var json = CatalogSnapshotMapper.Serialize(payload);
            if (padding > 0) json = json[..^1] + ",\"padding\":\"" + new string('x', padding) + "\"}";
            return new SyncOperation(id, device, SyncEntityKind.Wear, $"W00{index + 1}|2026-10-08", SyncOperationKind.WearWithLaundry,
                0, Now.AddMinutes(2), json);
        }).ToArray();
    }

    private sealed class Cloud(int laundryProtocol = 1) : ICloudWardrobeClient
    {
        public List<IReadOnlyList<SyncOperation>> Batches { get; } = [];
        public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken ct) => Task.FromResult(new SyncCapabilities(1, laundryProtocol));
        public Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken ct) => Task.CompletedTask;
        public Task<SyncPullResponse> PullAsync(long cursor, CancellationToken ct) => Task.FromResult(new SyncPullResponse(cursor, []));
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken ct)
        {
            Batches.Add(request.Operations.ToArray());
            return Task.FromResult<IReadOnlyList<SyncOperationReceipt>>(request.Operations.Select(o =>
                new SyncOperationReceipt(o.OperationId, SyncApplyStatus.Applied, 1, null)).ToArray());
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("wardrobe-desktop-laundry-");
        private readonly string _path;
        public WardrobeStore Store { get; }
        public Guid Device => Store.GetLocalSyncState().DeviceId;
        public Fixture() { _path = Path.Combine(_root.FullName, "wardrobe.db"); Store = new(_path, new HoldClock()); Store.Initialize(); }
        public DesktopSyncCoordinator Coordinator(ICloudWardrobeClient cloud) => new(Store, cloud,
            new LocalPhotoProvider(_root.FullName), new RemoteChangeApplier(Store), TimeProvider.System);
        public void Enqueue(SyncOperation operation, int ordinal)
        {
            using var connection = new SqliteConnection($"Data Source={_path};Pooling=False");
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO sync_outbox(operation_id,entity_kind,entity_id,kind,base_version,client_changed_at,payload_json,
                    photo_paths_json,created_at,acknowledged_revision)
                VALUES($op,$entity,$id,$kind,0,$time,$payload,'[]',$time,NULL);
                """;
            command.Parameters.AddWithValue("$op", operation.OperationId.ToString("D"));
            command.Parameters.AddWithValue("$entity", (int)operation.EntityKind);
            command.Parameters.AddWithValue("$id", operation.EntityId);
            command.Parameters.AddWithValue("$kind", (int)operation.Kind);
            command.Parameters.AddWithValue("$time", Now.AddSeconds(ordinal).ToString("O"));
            command.Parameters.AddWithValue("$payload", operation.PayloadJson);
            command.ExecuteNonQuery();
        }
        public void Dispose() => _root.Delete(true);
    }

    private sealed class HoldClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
