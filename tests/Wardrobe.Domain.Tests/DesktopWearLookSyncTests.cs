using Microsoft.Data.Sqlite;
using Wardrobe.Contracts;
using Wardrobe.DesktopSync;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Xunit;

namespace Wardrobe.Domain.Tests;

public sealed class DesktopWearLookSyncTests
{
    [Fact]
    public void RecordingWearAtomicallyQueuesLaundryWithLookAndReopensWithoutDuplicate()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        var day = new DateOnly(2026, 1, 1);
        Assert.True(store.RecordWear("W001", day));
        var usage = Assert.Single(store.GetPendingSyncOperations(), p => p.Operation.EntityKind == SyncEntityKind.Wear).Operation;
        Assert.Equal(SyncOperationKind.WearWithLaundry, usage.Kind);
        var envelope = CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(usage.PayloadJson);
        Assert.Equal(new[] { usage.OperationId }, envelope.GroupOperationIds);
        Assert.Equal(new[] { "W001" }, envelope.Look!.ItemIds);
        Assert.Equal(envelope.GroupId, envelope.Look.Id);
        Assert.Equal(0, envelope.Look.Version);
        Assert.Equal(1, envelope.GarmentBaseVersion);
        Assert.Equal(TimeSpan.FromHours(96), envelope.AvailableAtUtc - envelope.StartedAtUtc);
        Assert.Equal(usage.OperationId, store.GetById("W001")!.Laundry!.SourceWearOperationId);
        Assert.False(store.RecordWear("W001", day));
        var reopened = new WardrobeStore(Path.Combine(root, "wardrobe.db"));
        reopened.Initialize();
        Assert.Single(reopened.GetPendingSyncOperations(), p => p.Operation.EntityKind == SyncEntityKind.Wear);
    }

    [Fact]
    public void OutfitGroupKeepsSelectionOrderAndUsesOnlyNewWearManifest()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.Save(ClothingItem.Create("W002", "Pantalón"));
        var day = new DateOnly(2026, 1, 1);
        store.RecordWear("W001", day);
        var outfit = store.SaveOutfit("Capturado", new[] { "W002", "W001" });
        Assert.Equal(1, store.RecordOutfitWear(outfit, day));
        var operation = store.GetPendingSyncOperations().Last().Operation;
        Assert.Equal(SyncOperationKind.WearWithLaundry, operation.Kind);
        var group = CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson);
        Assert.Equal(new[] { "W002", "W001" }, group.Look!.ItemIds);
        Assert.Equal("Capturado", group.Look.SourceOutfitName);
        Assert.Equal(new[] { operation.OperationId }, group.GroupOperationIds);
        Assert.Equal(0, store.RecordOutfitWear(outfit, day));
    }

    [Fact]
    public void MixedOutfitRecordsAllWearButOnlyHoldsFrequentWashPieces()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.Save(ClothingItem.Create("W002", "Zapatillas"));
        var outfit = store.SaveOutfit("Mixto", ["W001", "W002"]);

        Assert.Equal(2, store.RecordOutfitWear(outfit, new(2026, 1, 1)));

        var envelopes = store.GetPendingSyncOperations().Where(p => p.Operation.Kind == SyncOperationKind.WearWithLaundry)
            .Select(p => CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(p.Operation.PayloadJson)).ToArray();
        Assert.Equal(2, envelopes.Length);
        Assert.True(envelopes.Single(e => e.Wear.ItemId == "W001").HasTimedLaundryHold);
        Assert.False(envelopes.Single(e => e.Wear.ItemId == "W002").HasTimedLaundryHold);
        Assert.Equal(Availability.Laundry, store.GetById("W001")!.Availability);
        Assert.Equal(Availability.Available, store.GetById("W002")!.Availability);
        Assert.Null(store.GetById("W002")!.Laundry);
    }

    [Fact]
    public void OfflineReadsExpireAt96HoursWhileMetadataEditsPreserveRawHold()
    {
        var clock = new UsageClock();
        var (original, root) = LocalSyncFixtures.CreateStore();
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"), clock);
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        var hold = store.GetById("W001")!.Laundry;
        clock.Advance(TimeSpan.FromHours(96) - TimeSpan.FromTicks(1));
        Assert.Equal(Availability.Laundry, store.GetAll().Single().Availability);
        clock.Advance(TimeSpan.FromTicks(1));
        var read = store.GetById("W001")!;
        Assert.Equal(Availability.Available, read.Availability);
        Assert.Equal(Availability.Available, store.GetAll().Single().Availability);
        Assert.Equal(hold, read.Laundry);
        read.Brand = "Editada";
        store.Save(read);
        var metadata = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson);
        Assert.Equal(Availability.Laundry, metadata.Availability);
        Assert.Equal(hold, metadata.Laundry);
        Assert.Equal(Availability.Available, store.GetById("W001")!.Availability);
    }

    [Fact]
    public void UndoAfterRestartUsesOriginalOperationAndPreservesLaterLaundry()
    {
        var clock = new UsageClock();
        var (_, root) = LocalSyncFixtures.CreateStore();
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"), clock);
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        var original = store.GetPendingSyncOperations().Last().Operation;
        clock.Advance(TimeSpan.FromHours(96));
        Assert.True(store.RecordWear("W001", new(2026, 1, 2)));
        var newer = store.GetById("W001")!.Laundry;
        store = new WardrobeStore(Path.Combine(root, "wardrobe.db"), clock);
        store.Initialize();
        Assert.True(store.RemoveWear("W001", new(2026, 1, 1)));
        var undo = store.GetPendingSyncOperations().Last().Operation;
        Assert.Equal(SyncOperationKind.UndoWear, undo.Kind);
        Assert.Equal(original.OperationId, CatalogSnapshotMapper.Deserialize<WearUndoSnapshot>(undo.PayloadJson).OriginalOperationId);
        Assert.Equal(newer, store.GetById("W001")!.Laundry);
        Assert.Single(store.GetWearHistory());
    }

    [Fact]
    public void LookHistorySurvivesSourceOutfitAndGarmentDeletionAndFiltersDates()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.Save(ClothingItem.Create("W002", "Pantalón"));
        var outfit = store.SaveOutfit("Original", new[] { "W002", "W001" });
        store.RecordOutfitWear(outfit, new(2026, 1, 1));
        store.ApplyRemoteSnapshot(new(1, new[] { new SyncChange(1, SyncEntityKind.Outfit, outfit, SyncOperationKind.Upsert, 1,
            DateTimeOffset.UtcNow, CatalogSnapshotMapper.Serialize(new OutfitSnapshot(outfit, "Editado", new[] { "W001" }, false, 1))) }));
        store.DeleteOutfit(outfit);
        store.Delete("W002");
        var reopened = new WardrobeStore(Path.Combine(root, "wardrobe.db"));
        reopened.Initialize();
        var look = Assert.Single(ReadLooks(reopened, new(2026, 1, 1), new(2026, 1, 1)));
        Assert.Equal("Original", look.SourceOutfitName);
        Assert.Equal(outfit, look.SourceOutfitId);
        Assert.Equal(new[] { "W002", "W001" }, look.ItemIds);
        Assert.Empty(ReadLooks(reopened, new(2026, 1, 2), new(2026, 1, 3)));
    }

    [Fact]
    public void DirectRemoteLookRevisionsAreImmutableAndTombstonesAreExcluded()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var id = Guid.NewGuid();
        var look = new WearLookSnapshot(id, new(2026, 1, 1), new[] { "deleted-item", "W001" }, "old-outfit", "Capturado", 1, false);
        store.ApplyRemoteSnapshot(LookPull(1, look));
        Assert.Equal(1, Assert.Single(ReadLooks(store, look.Date, look.Date)).Version);
        Assert.Throws<InvalidDataException>(() => store.ApplyRemoteSnapshot(LookPull(2, look with { SourceOutfitName = "Cambio", Version = 2 })));
        Assert.Equal(1, store.GetLocalSyncState().Cursor);
        store.ApplyRemoteSnapshot(LookPull(2, look with { Version = 2, IsDeleted = true }));
        Assert.Empty(ReadLooks(store, look.Date, look.Date));
        Assert.Empty(store.GetPendingSyncOperations());
    }

    [Fact]
    public void LegacyWearOnlyDatabaseOpensWithoutInventedLookOrSchemaLoss()
    {
        var (_, root) = LocalSyncFixtures.CreateStore();
        var path = Path.Combine(root, "wardrobe.db");
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                DROP TABLE wear_look_items; DROP TABLE wear_looks; DROP TABLE wear_sources; DROP TABLE usage_receipts;
                INSERT INTO clothing_items(id, category, condition, notes) VALUES('W001', 'Camisa', 0, 'legacy-note');
                INSERT INTO wear_history(item_id,worn_date) VALUES('W001','2026-01-01');
                """;
            command.ExecuteNonQuery();
        }
        var store = new WardrobeStore(path);
        store.Initialize();
        store.Initialize();
        Assert.Empty(ReadLooks(store, new(2026, 1, 1), new(2026, 1, 1)));
        Assert.Single(store.GetWearHistory());
        Assert.Equal("legacy-note", store.GetById("W001")!.Notes);
        Assert.True(store.RemoveWear("W001", new(2026, 1, 1)));
        Assert.Equal(SyncOperationKind.Delete, Assert.Single(store.GetPendingSyncOperations()).Operation.Kind);
    }

    [Fact]
    public void PendingUsageSurvivesEarlierRemoteGarmentPull()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var item = ClothingItem.Create("W001", "Camisa");
        store.Save(item);
        store.RecordWear("W001", new(2026, 1, 1));
        var usage = store.GetPendingSyncOperations().Last().Operation;
        store.ApplyRemoteSnapshot(new(1, new[] { new SyncChange(1, SyncEntityKind.Garment, "W001", SyncOperationKind.Upsert, 1,
            DateTimeOffset.UtcNow, CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, false, null, 1))) }));
        Assert.Equal(usage.OperationId, store.GetById("W001")!.Laundry!.Id);
        Assert.Contains(store.GetPendingSyncOperations(), p => p.Operation.OperationId == usage.OperationId);
        Assert.Single(ReadLooks(store, new(2026, 1, 1), new(2026, 1, 1)));
    }

    private static IReadOnlyList<WearLookSnapshot> ReadLooks(WardrobeStore store, DateOnly from, DateOnly to)
        => store.GetWearLooks(from, to);

    [Fact]
    public async Task NewLookGroupsRequireWearLookCapabilityBeforeAnyUploadOrPush()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        var cloud = new UsageCloud { LookProtocol = 0 };
        var result = await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.NotEmpty(result.RecoverableErrors);
        Assert.Empty(cloud.Batches);
        Assert.Equal(0, cloud.Uploads);
        Assert.Equal(2, store.GetPendingSyncOperations().Count);
    }

    [Fact]
    public async Task RejectedGroupKeepsDurableReviewAndNeverBlindlyRetriesOrRenews()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        var original = store.GetPendingSyncOperations().Last().Operation;
        var cloud = new UsageCloud { RejectUsage = true };
        var result = await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Equal(new[] { "laundry_target_changed" }, result.RecoverableErrors);
        var status = Assert.Single(store.GetWearLookStatuses(new(2026, 1, 1), new(2026, 1, 1)));
        Assert.Equal(WearLookPhase.NeedsReview, status.Phase);
        Assert.Equal("laundry_target_changed", status.RejectionDetail);
        Assert.Equal(0, status.Look.Version);
        Assert.Equal(new[] { original.OperationId }, status.SourceOperationIds);
        Assert.False(store.RemoveWear("W001", new(2026, 1, 1)));
        store = new WardrobeStore(Path.Combine(root, "wardrobe.db"));
        store.Initialize();
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Single(cloud.Batches);
        Assert.Empty(store.GetPendingSyncOperations());
        Assert.Equal(WearLookPhase.NeedsReview, Assert.Single(store.GetWearLookStatuses(new(2026, 1, 1), new(2026, 1, 1))).Phase);
    }

    [Fact]
    public async Task LostAcknowledgementReplaysSameUnitAndPullsOneAcceptedLookAcrossDevices()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        var before = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        var cloud = new UsageCloud { LoseResponse = true };
        await Assert.ThrowsAsync<HttpRequestException>(() => Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None));
        store = new WardrobeStore(Path.Combine(root, "wardrobe.db"));
        store.Initialize();
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Equal(before, cloud.Batches[1]);
        Assert.Empty(store.GetPendingSyncOperations());
        var status = Assert.Single(store.GetWearLookStatuses(new(2026, 1, 1), new(2026, 1, 1)));
        Assert.Equal(WearLookPhase.Accepted, status.Phase);
        Assert.Equal(1, status.Look.Version);
        var (other, _) = LocalSyncFixtures.CreateStore();
        other.ApplyRemoteSnapshot(await cloud.PullAsync(0, CancellationToken.None));
        Assert.Equal(status.Look.Id, Assert.Single(other.GetWearLooks(status.Look.Date, status.Look.Date)).Id);
        Assert.Single(cloud.Changes, c => c.EntityKind == SyncEntityKind.WearLook);
        Assert.True(store.RemoveWear("W001", status.Look.Date));
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Empty(store.GetWearLooks(status.Look.Date, status.Look.Date));
    }

    [Fact]
    public async Task GroupRemainsWholeAtOneHundredOperationBatchBoundary()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        for (var i = 0; i < 97; i++) store.Save(ClothingItem.Create($"W{i:000}", "Camisa"));
        var outfit = store.SaveOutfit("Orden", new[] { "W002", "W000", "W001" });
        store.RecordOutfitWear(outfit, new(2026, 1, 1));
        var cloud = new UsageCloud();
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Equal(new[] { 98, 3 }, cloud.Batches.Select(b => b.Length));
        Assert.All(cloud.Batches[1], o => Assert.Equal(SyncOperationKind.WearWithLaundry, o.Kind));
        Assert.Equal(new[] { "W002", "W000", "W001" }, Assert.Single(store.GetWearLooks(new(2026, 1, 1), new(2026, 1, 1))).ItemIds);
    }

    private static DesktopSyncCoordinator Coordinator(WardrobeStore store, ICloudWardrobeClient cloud) =>
        new(store, cloud, new LocalPhotoProvider(Path.Combine(Path.GetTempPath(), "unused-task5-photos")), new RemoteChangeApplier(store), TimeProvider.System);

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ImportedNewWearWithoutLocalSourceCannotUseLegacyDeleteFallback(bool includeLook, bool includeHold)
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var start = DateTimeOffset.UtcNow;
        var operationId = Guid.NewGuid();
        var item = ClothingItem.Create("W001", "Camisa");
        item.Availability = includeHold ? Availability.Laundry : Availability.Available;
        item.Laundry = includeHold ? new(operationId, operationId, start, start.AddHours(96)) : null;
        var day = new DateOnly(2026, 1, 1);
        var look = new WearLookSnapshot(Guid.NewGuid(), day, new[] { "W001" }, null, null, 1, false);
        var changes = new List<SyncChange> {
            new SyncChange(1, SyncEntityKind.Garment, "W001", SyncOperationKind.Upsert, 2, start, CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, false, null, 2))),
            new SyncChange(2, SyncEntityKind.Wear, "W001|2026-01-01", SyncOperationKind.Upsert, 1, start, CatalogSnapshotMapper.Serialize(new WearSnapshot("W001", day, false, 1))) };
        if (includeLook) changes.Add(new(3, SyncEntityKind.WearLook, look.Id.ToString("D"), SyncOperationKind.Upsert, 1, start, CatalogSnapshotMapper.Serialize(look)));
        store.ApplyRemoteSnapshot(new(changes.Count, changes));
        Assert.False(store.RemoveWear("W001", day));
        Assert.False(store.CanUndoWear("W001", day));
        Assert.Single(store.GetWearHistory());
        Assert.Equal(item.Laundry, store.GetById("W001")!.Laundry);
        Assert.Equal(includeLook ? 1 : 0, store.GetWearLooks(day, day).Count);
        Assert.Empty(store.GetPendingSyncOperations());
    }

    [Fact]
    public async Task LooklessLaundryGroupsStillSyncWithoutInventingHistory()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        using (var db = new SqliteConnection($"Data Source={Path.Combine(root, "wardrobe.db")};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "UPDATE sync_outbox SET payload_json = json_remove(payload_json, '$.look') WHERE kind = 4; DELETE FROM wear_look_items; DELETE FROM wear_looks; DELETE FROM wear_sources;";
            command.ExecuteNonQuery();
        }
        var cloud = new UsageCloud { LookProtocol = 0 };
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Single(store.GetWearHistory());
        Assert.Empty(store.GetWearLooks(new(2026, 1, 1), new(2026, 1, 1)));
        Assert.Empty(store.GetPendingSyncOperations());
    }

    [Fact]
    public async Task WearPulledBeforeReceiptRecoversOnlyMatchingSourceProvenanceOnReplay()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        var day = new DateOnly(2026, 1, 1);
        store.RecordWear("W001", day);
        var cloud = new UsageCloud();
        await cloud.PushAsync(new(store.GetPendingSyncOperations().Select(p => p.Operation).ToArray()), CancellationToken.None);
        store.ApplyRemoteSnapshot(await cloud.PullAsync(0, CancellationToken.None));
        Assert.False(store.CanUndoWear("W001", day));
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.True(store.CanUndoWear("W001", day));
        Assert.True(store.RemoveWear("W001", day));
    }

    [Fact]
    public async Task InconsistentCompanionLookStopsWholeQueueBeforeUploadOrAcknowledgement()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.Save(ClothingItem.Create("W002", "Pantalón"));
        var outfit = store.SaveOutfit("Grupo", new[] { "W001", "W002" });
        store.RecordOutfitWear(outfit, new(2026, 1, 1));
        var operation = store.GetPendingSyncOperations().Last().Operation;
        var envelope = CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson);
        using (var db = new SqliteConnection($"Data Source={Path.Combine(root, "wardrobe.db")};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "UPDATE sync_outbox SET payload_json = $payload WHERE operation_id = $id";
            command.Parameters.AddWithValue("$id", operation.OperationId.ToString("D"));
            command.Parameters.AddWithValue("$payload", CatalogSnapshotMapper.Serialize(envelope with { Look = envelope.Look! with { SourceOutfitName = "Mismatch" } }));
            command.ExecuteNonQuery();
        }
        var cloud = new UsageCloud();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None));
        Assert.Empty(cloud.Batches);
        Assert.Equal(0, cloud.Uploads);
        Assert.Equal(5, store.GetPendingSyncOperations().Count);
    }

    [Fact]
    public async Task MigrationPreservesUsageEnvelopesWithoutExportingOptimisticHoldOrPlainWear()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        var originals = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        await store.EnqueueCompleteLocalSnapshotAsync(CancellationToken.None);
        await store.EnqueueCompleteLocalSnapshotAsync(CancellationToken.None);
        Assert.Equal(originals, store.GetPendingSyncOperations().Select(p => p.Operation));
        var cloud = new UsageCloud();
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Equal(1, Assert.Single(store.GetWearLooks(new(2026, 1, 1), new(2026, 1, 1))).Version);
    }

    [Fact]
    public void UndoPreservingLaterHoldDoesNotInventAnotherPlannedGarmentRevision()
    {
        var clock = new UsageClock();
        var (_, root) = LocalSyncFixtures.CreateStore();
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"), clock);
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        clock.Advance(TimeSpan.FromHours(96));
        store.RecordWear("W001", new(2026, 1, 2));
        store.RemoveWear("W001", new(2026, 1, 1));
        clock.Advance(TimeSpan.FromHours(96));
        store.RecordWear("W001", new(2026, 1, 3));
        var envelope = CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson);
        Assert.Equal(3, envelope.GarmentBaseVersion);
    }

    [Fact]
    public void AcknowledgedButUnpulledExpiredHoldAddsExpiryToPlannedVersions()
    {
        var clock = new UsageClock();
        var (_, root) = LocalSyncFixtures.CreateStore();
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"), clock);
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        var queued = store.GetPendingSyncOperations();
        store.MarkSyncAcknowledged(new[] { new SyncOperationReceipt(queued[0].Operation.OperationId, SyncApplyStatus.Applied, 1, null),
            new SyncOperationReceipt(queued[1].Operation.OperationId, SyncApplyStatus.Applied, 2, null) });
        Assert.Equal(WearLookPhase.AwaitingRevision, Assert.Single(store.GetWearLookStatuses(new(2026, 1, 1), new(2026, 1, 1))).Phase);
        clock.Advance(TimeSpan.FromHours(96));
        store.RecordWear("W001", new(2026, 1, 2));
        var envelope = CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson);
        Assert.Equal(3, envelope.GarmentBaseVersion);
    }

    [Fact]
    public void UndoOfAlreadyExpiredUnsentUsageDoesNotPlanGarmentReleaseRevision()
    {
        var clock = new UsageClock();
        var (_, root) = LocalSyncFixtures.CreateStore();
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"), clock);
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        clock.Advance(TimeSpan.FromHours(96));
        Assert.True(store.RemoveWear("W001", new(2026, 1, 1)));
        Assert.True(store.RecordWear("W001", new(2026, 1, 2)));
        var envelope = CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson);
        Assert.Equal(2, envelope.GarmentBaseVersion);
    }

    [Fact]
    public void LegacyOutboxUpgradePreservesPayloadsKeysAndOrderAcrossReopen()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.Save(ClothingItem.Create("W002", "Pantalón"));
        var original = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        using (var db = new SqliteConnection($"Data Source={Path.Combine(root, "wardrobe.db")};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "ALTER TABLE sync_outbox DROP COLUMN queue_order";
            command.ExecuteNonQuery();
        }
        store.Initialize();
        Assert.Equal(original, store.GetPendingSyncOperations().Select(p => p.Operation));
        store.Save(ClothingItem.Create("W003", "Zapatos"));
        var reopened = new WardrobeStore(Path.Combine(root, "wardrobe.db"));
        reopened.Initialize();
        Assert.Equal(new[] { "W001", "W002", "W003" }, reopened.GetPendingSyncOperations().Select(p => p.Operation.EntityId));
    }

    [Fact]
    public void ContradictoryReceiptCannotDowngradeAlreadyAcknowledgedUsageProvenance()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var day = new DateOnly(2026, 1, 1);
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", day);
        var operation = store.GetPendingSyncOperations().Last().Operation;
        store.MarkSyncAcknowledged(new[] { new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Applied, 2, null) });
        Assert.Throws<InvalidDataException>(() => store.MarkSyncAcknowledged(new[] {
            new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Rejected, 0, "invalid_operation") }));
        Assert.Equal(WearLookPhase.AwaitingRevision, Assert.Single(store.GetWearLookStatuses(day, day)).Phase);
        Assert.True(store.CanUndoWear("W001", day));
        Assert.Empty(store.GetUsageSyncRejections());
    }

    [Fact]
    public async Task NewLookOnUnjournaledLegacyCatalogQueuesPrerequisitesBeforeUsage()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        using (var db = new SqliteConnection($"Data Source={Path.Combine(root, "wardrobe.db")};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = """
                INSERT INTO clothing_items(id, category, condition) VALUES('W001', 'Camisa', 0), ('W002', 'Pantalón', 0);
                INSERT INTO wear_history(item_id, worn_date) VALUES('W001', '2026-01-01');
                """;
            command.ExecuteNonQuery();
        }
        var outfit = store.SaveOutfit("Legacy selection", new[] { "W001", "W002" });
        store.RecordOutfitWear(outfit, new(2026, 1, 1));
        var operations = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        Assert.Equal(2, operations.Count(o => o.EntityKind == SyncEntityKind.Garment));
        Assert.All(operations.Take(2), o => Assert.Equal(SyncEntityKind.Garment, o.EntityKind));
        Assert.Contains(operations, o => o.EntityKind == SyncEntityKind.Wear && o.EntityId == "W001|2026-01-01" && o.Kind == SyncOperationKind.Upsert);
        Assert.Equal(SyncOperationKind.WearWithLaundry, operations.Last().Kind);
        Assert.Equal(1, CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(operations.Last().PayloadJson).GarmentBaseVersion);
        await store.EnqueueCompleteLocalSnapshotAsync(CancellationToken.None);
        Assert.Single(store.GetPendingSyncOperations(), p => p.Operation.Kind == SyncOperationKind.WearWithLaundry);
        Assert.DoesNotContain(store.GetPendingSyncOperations(), p => p.Operation.EntityKind == SyncEntityKind.WearLook);
    }

    [Fact]
    public async Task GroupUndoOnlyHidesAfterAllOriginalMembersAndDoesNotEraseNewerSameDayWear()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.Save(ClothingItem.Create("W002", "Pantalón"));
        var outfit = store.SaveOutfit("Grupo", new[] { "W001", "W002" });
        var day = new DateOnly(2026, 1, 1);
        store.RecordOutfitWear(outfit, day);
        var cloud = new UsageCloud();
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.True(store.CanUndoWear("W001", day));
        Assert.True(store.RemoveWear("W001", day));
        Assert.Single(store.GetWearLooks(day, day));
        Assert.True(store.RecordWear("W001", day));
        Assert.True(store.RemoveWear("W002", day));
        Assert.Equal(2, store.GetWearLooks(day, day).Count);
        var last = store.GetById("W001")!.Laundry;
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Equal(last, store.GetById("W001")!.Laundry);
        Assert.Single(store.GetWearHistory());
        Assert.Equal(2, store.GetWearLooks(day, day).Count);
    }

    [Fact]
    public async Task FullSequentialGroupUndoTombstonesOnlyAfterLastAcceptedMember()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.Save(ClothingItem.Create("W002", "Pantalón"));
        var outfit = store.SaveOutfit("Grupo", new[] { "W001", "W002" });
        var day = new DateOnly(2026, 1, 1);
        store.RecordOutfitWear(outfit, day);
        var cloud = new UsageCloud();
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        store.RemoveWear("W001", day);
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Single(store.GetWearLooks(day, day));
        store.RemoveWear("W002", day);
        Assert.Empty(store.GetWearLooks(day, day));
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Empty(store.GetWearLooks(day, day));
        Assert.Empty(store.GetWearHistory());
        Assert.All(store.GetAll(), item => Assert.Equal(Availability.Available, item.Availability));
        Assert.Equal(2, cloud.Changes.Last(c => c.EntityKind == SyncEntityKind.WearLook).EntityVersion);
    }

    [Fact]
    public async Task RejectedUndoRestoresSourceProjectionAndDurableReview()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        var day = new DateOnly(2026, 1, 1);
        store.RecordWear("W001", day);
        var cloud = new UsageCloud { RejectUndo = true };
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        var before = store.GetById("W001")!.Laundry;
        store.RemoveWear("W001", day);
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Single(store.GetWearHistory());
        Assert.Equal(before, store.GetById("W001")!.Laundry);
        Assert.Equal(WearLookPhase.NeedsReview, Assert.Single(store.GetWearLookStatuses(day, day)).Phase);
        Assert.False(store.CanUndoWear("W001", day));
        var batches = cloud.Batches.Count;
        await Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None);
        Assert.Equal(batches, cloud.Batches.Count);
    }

    [Fact]
    public void RemoteReplacementPreventsUndoAndPreservesOriginalLook()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var day = new DateOnly(2026, 1, 1);
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", day);
        store.ApplyRemoteSnapshot(new(1, new[] { new SyncChange(1, SyncEntityKind.Wear, "W001|2026-01-01", SyncOperationKind.Upsert, 7,
            DateTimeOffset.UtcNow, CatalogSnapshotMapper.Serialize(new WearSnapshot("W001", day, false, 7))) }));
        Assert.False(store.CanUndoWear("W001", day));
        Assert.False(store.RemoveWear("W001", day));
        Assert.Single(store.GetWearHistory());
        Assert.Single(store.GetWearLooks(day, day));
        Assert.DoesNotContain(store.GetPendingSyncOperations(), p => p.Operation.Kind is SyncOperationKind.Delete or SyncOperationKind.UndoWear);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    public void RemoteReplacementCannotAuthorizeUndoOfPlannedOfflineReplacement(long remoteVersion)
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        var day = new DateOnly(2026, 1, 1);
        store.Save(ClothingItem.Create("W001", "Camisa"));
        Assert.True(store.RecordWear("W001", day));
        Assert.True(store.RemoveWear("W001", day));
        Assert.True(store.RecordWear("W001", day));
        var before = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        store.ApplyRemoteSnapshot(new(1, new[] { new SyncChange(1, SyncEntityKind.Wear, "W001|2026-01-01",
            SyncOperationKind.Upsert, remoteVersion, DateTimeOffset.UtcNow,
            CatalogSnapshotMapper.Serialize(new WearSnapshot("W001", day, false, remoteVersion))) }));
        Assert.False(store.CanUndoWear("W001", day));
        Assert.False(store.RemoveWear("W001", day));
        Assert.Single(store.GetWearHistory());
        Assert.Equal(2, store.GetWearLooks(day, day).Count);
        Assert.Equal(before, store.GetPendingSyncOperations().Select(p => p.Operation));
    }

    [Fact]
    public void PendingUsageCannotReplaceRemoteUnavailableHoldBasedOnOlderTimestamp()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        var local = store.GetById("W001")!.Laundry!;
        var foreign = Guid.NewGuid();
        var item = ClothingItem.Create("W001", "Camisa");
        item.Availability = Availability.Laundry;
        item.Laundry = new(foreign, foreign, local.StartedAtUtc.AddHours(-1), local.AvailableAtUtc.AddHours(-1));
        store.ApplyRemoteSnapshot(new(1, new[] { new SyncChange(1, SyncEntityKind.Garment, "W001", SyncOperationKind.Upsert, 1,
            DateTimeOffset.UtcNow, CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, false, null, 1))) }));
        Assert.Equal(item.Laundry, store.GetById("W001")!.Laundry);
        Assert.Equal(Availability.Laundry, store.GetById("W001")!.Availability);
    }

    [Fact]
    public void GenericConflictRestoreCannotRewriteWearBelongingToImmutableLook()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        var day = new DateOnly(2026, 1, 1);
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", day);
        store.RemoveWear("W001", day);
        var before = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        using (var db = new SqliteConnection($"Data Source={Path.Combine(root, "wardrobe.db")};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO sync_conflicts(server_revision,entity_kind,entity_id,replaced_payload_json,recorded_at) VALUES(99,3,'W001|2026-01-01',$payload,$now)";
            command.Parameters.AddWithValue("$payload", CatalogSnapshotMapper.Serialize(new WearSnapshot("W001", day, false, 0)));
            command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            command.ExecuteNonQuery();
        }
        Assert.False(store.RestoreSyncConflict(99));
        Assert.Empty(store.GetWearHistory());
        Assert.Empty(store.GetWearLooks(day, day));
        Assert.Equal(before, store.GetPendingSyncOperations().Select(p => p.Operation));
    }

    [Fact]
    public void DeviceRebindingPreservesDurableOriginalSourceIdentity()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.RecordWear("W001", new(2026, 1, 1));
        var source = store.GetPendingSyncOperations().Last().Operation;
        var newDevice = Guid.NewGuid();
        store.BindSyncDevice(newDevice);
        Assert.Equal(newDevice, store.GetPendingSyncOperations().Last().Operation.DeviceId);
        using var db = new SqliteConnection($"Data Source={Path.Combine(root, "wardrobe.db")};Pooling=False");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT device_id, operation_id FROM wear_sources";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(source.DeviceId.ToString("D"), reader.GetString(0));
        Assert.Equal(source.OperationId.ToString("D"), reader.GetString(1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void VersionPlanningCountsPendingUsageOrAuthoritativeExpiryExactlyOnce(bool authoritative)
    {
        var clock = new UsageClock();
        var (_, root) = LocalSyncFixtures.CreateStore();
        var store = new WardrobeStore(Path.Combine(root, "wardrobe.db"), clock);
        var item = ClothingItem.Create("W001", "Camisa");
        if (authoritative)
        {
            var id = Guid.NewGuid();
            item.Availability = Availability.Laundry;
            item.Laundry = new(id, id, clock.GetUtcNow(), clock.GetUtcNow().AddHours(96));
            store.ApplyRemoteSnapshot(new(1, new[] { new SyncChange(1, SyncEntityKind.Garment, item.Id, SyncOperationKind.Upsert, 2,
                clock.GetUtcNow(), CatalogSnapshotMapper.Serialize(CatalogSnapshotMapper.ToGarment(item, false, null, 2))) }));
        }
        else { store.Save(item); store.RecordWear(item.Id, new(2026, 1, 1)); }
        clock.Advance(TimeSpan.FromHours(96));
        Assert.True(store.RecordWear(item.Id, new(2026, 1, 2)));
        var last = CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(store.GetPendingSyncOperations().Last().Operation.PayloadJson);
        Assert.Equal(authoritative ? 3 : 2, last.GarmentBaseVersion);
    }

    [Fact]
    public async Task IncompleteGroupReceiptsCannotPartiallyAcknowledgeOrAcceptHistory()
    {
        var (store, _) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.Save(ClothingItem.Create("W002", "Pantalón"));
        var outfit = store.SaveOutfit("Grupo", new[] { "W001", "W002" });
        store.RecordOutfitWear(outfit, new(2026, 1, 1));
        var ids = store.GetPendingSyncOperations().Select(p => p.Operation.OperationId).ToArray();
        var cloud = new UsageCloud { IncompleteReceipt = true };
        await Assert.ThrowsAsync<InvalidDataException>(() => Coordinator(store, cloud).SynchronizeAsync(CancellationToken.None));
        Assert.Equal(ids, store.GetPendingSyncOperations().Select(p => p.Operation.OperationId));
        Assert.Equal(WearLookPhase.Pending, Assert.Single(store.GetWearLookStatuses(new(2026, 1, 1), new(2026, 1, 1))).Phase);
        Assert.Equal(0, store.GetLocalSyncState().Cursor);
    }

    [Fact]
    public void FailedSecondMemberWriteRollsBackWearLooksHoldsAndEntireJournalUnit()
    {
        var (store, root) = LocalSyncFixtures.CreateStore();
        store.Save(ClothingItem.Create("W001", "Camisa"));
        store.Save(ClothingItem.Create("W002", "Pantalón"));
        var outfit = store.SaveOutfit("Grupo", new[] { "W001", "W002" });
        var before = store.GetPendingSyncOperations().Select(p => p.Operation).ToArray();
        using (var db = new SqliteConnection($"Data Source={Path.Combine(root, "wardrobe.db")};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "CREATE TRIGGER fail_second BEFORE INSERT ON wear_history WHEN NEW.item_id = 'W002' BEGIN SELECT RAISE(ABORT, 'synthetic failure'); END";
            command.ExecuteNonQuery();
        }
        Assert.Throws<SqliteException>(() => store.RecordOutfitWear(outfit, new(2026, 1, 1)));
        Assert.Empty(store.GetWearHistory());
        Assert.Empty(store.GetWearLooks(new(2026, 1, 1), new(2026, 1, 1)));
        Assert.All(store.GetAll(), item => Assert.Null(item.Laundry));
        Assert.Equal(before, store.GetPendingSyncOperations().Select(p => p.Operation));
    }

    private sealed class UsageCloud : ICloudWardrobeClient
    {
        public int LookProtocol { get; init; } = 1;
        public bool RejectUsage { get; init; }
        public bool RejectUndo { get; init; }
        public bool IncompleteReceipt { get; init; }
        public bool LoseResponse { get; set; }
        public int Uploads { get; private set; }
        public List<SyncOperation[]> Batches { get; } = [];
        public List<SyncChange> Changes { get; } = [];
        private readonly Dictionary<Guid, SyncOperationReceipt> _receipts = [];
        private readonly Dictionary<(SyncEntityKind, string), long> _versions = [];
        private readonly Dictionary<string, GarmentSnapshot> _garments = [];
        private readonly Dictionary<Guid, WearWithLaundrySnapshot> _sources = [];
        private readonly HashSet<Guid> _undone = [];
        public Task<SyncCapabilities> GetCapabilitiesAsync(CancellationToken ct) => Task.FromResult(new SyncCapabilities(1, 2) { WearLookProtocol = LookProtocol });
        public Task UploadIfMissingAsync(DesktopMediaUpload upload, CancellationToken ct) { Uploads++; return Task.CompletedTask; }
        public Task<SyncPullResponse> PullAsync(long after, CancellationToken ct) => Task.FromResult(new SyncPullResponse(Changes.Count, Changes.Where(c => c.ServerRevision > after).ToArray()));
        private long Revision(SyncEntityKind kind, string id, SyncOperationKind operation, string payload)
        {
            var version = _versions.GetValueOrDefault((kind, id)) + 1;
            _versions[(kind, id)] = version;
            Changes.Add(new(Changes.Count + 1, kind, id, operation, version, DateTimeOffset.UtcNow, payload));
            return Changes.Count;
        }
        public Task<IReadOnlyList<SyncOperationReceipt>> PushAsync(SyncPushRequest request, CancellationToken ct)
        {
            Batches.Add(request.Operations.ToArray());
            var result = new List<SyncOperationReceipt>();
            foreach (var operation in request.Operations)
            {
                if (_receipts.TryGetValue(operation.OperationId, out var replay)) { result.Add(replay); continue; }
                if (operation.Kind == SyncOperationKind.WearWithLaundry && RejectUsage)
                { var reject = new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Rejected, 0, "laundry_target_changed"); _receipts[operation.OperationId] = reject; result.Add(reject); continue; }
                if (operation.Kind == SyncOperationKind.UndoWear && RejectUndo)
                { var reject = new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Rejected, 0, "undo_target_changed"); _receipts[operation.OperationId] = reject; result.Add(reject); continue; }
                long revision;
                if (operation.Kind == SyncOperationKind.WearWithLaundry)
                {
                    var envelope = CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson);
                    Assert.Equal(_versions.GetValueOrDefault((SyncEntityKind.Garment, envelope.Wear.ItemId)), envelope.GarmentBaseVersion);
                    Assert.Equal(envelope.GroupOperationIds.OrderBy(g => g.ToString("N"), StringComparer.Ordinal), envelope.GroupOperationIds);
                    _sources[operation.OperationId] = envelope;
                    revision = Revision(SyncEntityKind.Wear, operation.EntityId, SyncOperationKind.Upsert, CatalogSnapshotMapper.Serialize(envelope.Wear with { Version = operation.BaseVersion + 1 }));
                    var garment = _garments[envelope.Wear.ItemId] with { Version = envelope.GarmentBaseVersion + 1, Availability = Availability.Laundry,
                        Laundry = new(operation.OperationId, operation.OperationId, envelope.StartedAtUtc, envelope.AvailableAtUtc) };
                    _garments[garment.Id] = garment;
                    Revision(SyncEntityKind.Garment, garment.Id, SyncOperationKind.Upsert, CatalogSnapshotMapper.Serialize(garment));
                    if (envelope.Look is { } look && envelope.GroupOperationIds.All(id => _sources.ContainsKey(id)))
                        Revision(SyncEntityKind.WearLook, look.Id.ToString("D"), SyncOperationKind.Upsert, CatalogSnapshotMapper.Serialize(look with { Version = 1 }));
                }
                else if (operation.Kind == SyncOperationKind.UndoWear)
                {
                    var undo = CatalogSnapshotMapper.Deserialize<WearUndoSnapshot>(operation.PayloadJson);
                    var envelope = _sources[undo.OriginalOperationId];
                    revision = Revision(SyncEntityKind.Wear, operation.EntityId, SyncOperationKind.Delete,
                        CatalogSnapshotMapper.Serialize(new WearSnapshot(undo.ItemId, undo.Date, true, _versions[(SyncEntityKind.Wear, operation.EntityId)] + 1)));
                    _undone.Add(undo.OriginalOperationId);
                    if (_garments[undo.ItemId].Laundry?.Id == undo.OriginalOperationId)
                    {
                        var garment = _garments[undo.ItemId] with { Availability = Availability.Available, Laundry = null, Version = _versions[(SyncEntityKind.Garment, undo.ItemId)] + 1 };
                        _garments[undo.ItemId] = garment;
                        Revision(SyncEntityKind.Garment, undo.ItemId, SyncOperationKind.Upsert, CatalogSnapshotMapper.Serialize(garment));
                    }
                    if (envelope.Look is { } look && envelope.GroupOperationIds.All(id => _undone.Contains(id) &&
                        _versions.GetValueOrDefault((SyncEntityKind.Wear, $"{_sources[id].Wear.ItemId}|{_sources[id].Wear.Date:yyyy-MM-dd}")) == _sources[id].Wear.Version + 2))
                        Revision(SyncEntityKind.WearLook, look.Id.ToString("D"), SyncOperationKind.Delete, CatalogSnapshotMapper.Serialize(look with { Version = 2, IsDeleted = true }));
                }
                else
                {
                    var payload = operation.PayloadJson;
                    if (operation.EntityKind == SyncEntityKind.Garment)
                    {
                        var garment = CatalogSnapshotMapper.Deserialize<GarmentSnapshot>(payload) with { Version = _versions.GetValueOrDefault((SyncEntityKind.Garment, operation.EntityId)) + 1 };
                        _garments[garment.Id] = garment;
                        payload = CatalogSnapshotMapper.Serialize(garment);
                    }
                    revision = Revision(operation.EntityKind, operation.EntityId, operation.Kind, payload);
                }
                var receipt = new SyncOperationReceipt(operation.OperationId, SyncApplyStatus.Applied, revision, null);
                _receipts[operation.OperationId] = receipt;
                result.Add(receipt);
            }
            if (LoseResponse) { LoseResponse = false; throw new HttpRequestException("Lost acknowledgement after atomic acceptance"); }
            if (IncompleteReceipt) result.RemoveAt(result.Count - 1);
            return Task.FromResult<IReadOnlyList<SyncOperationReceipt>>(result);
        }
    }

    private static SyncPullResponse LookPull(long revision, WearLookSnapshot look) => new(revision,
        new[] { new SyncChange(revision, SyncEntityKind.WearLook, look.Id.ToString("D"), look.IsDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert,
            look.Version, DateTimeOffset.UtcNow, CatalogSnapshotMapper.Serialize(look)) });

    internal sealed class UsageClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 10, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
        public void Advance(TimeSpan elapsed) => _now += elapsed;
    }
}
