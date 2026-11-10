using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Wardrobe.App.Today;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Wardrobe.Persistence;
using Wardrobe.Persistence.Sync;
using Wardrobe.Today;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class DesktopAdaptiveContextTests
{
    private static readonly DateOnly Day = new(2026, 10, 5);
    private static readonly DateTimeOffset Now = new(2026, 10, 5, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid ProfileId = Guid.Parse("20000000-0000-4000-8000-000000000001");
    private static readonly Guid AcceptedId = Guid.Parse("20000000-0000-4000-8000-000000000002");
    private static readonly Guid CandidateId = Guid.Parse("20000000-0000-4000-8000-000000000003");

    [Fact]
    public void AcceptedLookKeepsItsCapturedContentsWithoutSavedOutfitsOrIndividualHistory()
    {
        using var fixture = new CatalogFixture();
        var look = Look(AcceptedId, Day.AddDays(-1));
        fixture.Pull(1, look);

        var input = fixture.Read();
        var context = DesktopTodayCatalog.ReadRecommendationContext(fixture.Store, fixture.Store.GetAll(), Day, Now);

        foreach (var mapped in new[] { Assert.Single(input.WornLooks), Assert.Single(context.WornLooks) })
        {
            Assert.Equal(look.Id, mapped.Id);
            Assert.Equal(look.Date, mapped.Date);
            Assert.Equal(new[] { "W002", "W001", "W003" }, mapped.ItemIds);
            Assert.Equal("captured-outfit", mapped.SourceOutfitId);
            Assert.Equal("Captured before editing", mapped.SourceOutfitName);
        }
        Assert.Empty(input.History);
        Assert.Empty(input.Preferences);
        Assert.Empty(input.SavedOutfits);
        Assert.NotNull(input.LearningWardrobe);
        Assert.NotNull(context.LearningWardrobe);
        Assert.Equal(new[] { "W001", "W002", "W003" }, input.LearningWardrobe.Select(g => g.Id));
        Assert.Equal(input.LearningWardrobe.Select(g => g.Id), context.LearningWardrobe.Select(g => g.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConfirmedLocalLookSurvivesOfflineReopeningWhilePendingOrAwaitingRevision(bool acknowledged)
    {
        using var fixture = new CatalogFixture();
        Assert.Equal(3, fixture.Store.RecordLookWear(["W002", "W001", "W003"], Day));
        if (acknowledged)
        {
            var receipts = fixture.Store.GetPendingSyncOperations().Where(p => p.Operation.Kind == SyncOperationKind.WearWithLaundry)
                .Select((p, index) => new SyncOperationReceipt(p.Operation.OperationId, SyncApplyStatus.Applied, index + 1, null)).ToArray();
            Assert.Equal(3, receipts.Length);
            fixture.Store.MarkSyncAcknowledged(receipts);
        }
        var status = Assert.Single(fixture.Store.GetWearLookStatuses(Day, Day));
        Assert.Equal(acknowledged ? WearLookPhase.AwaitingRevision : WearLookPhase.Pending, status.Phase);
        var operations = fixture.Store.GetPendingSyncOperations().Select(p => p.Operation.OperationId).ToArray();
        var reopened = new WardrobeStore(fixture.DatabasePath, new FixedClock());
        reopened.Initialize();

        var input = new DesktopTodayCatalog(reopened, () => ProfileId, new FixedClock()).Read();

        var mapped = Assert.Single(input.WornLooks);
        Assert.Equal(status.Look.Id, mapped.Id);
        Assert.Equal(Day, mapped.Date);
        Assert.Equal(new[] { "W002", "W001", "W003" }, mapped.ItemIds);
        Assert.Equal(3, input.History.Count);
        Assert.Empty(input.Preferences);
        Assert.Equal(operations, reopened.GetPendingSyncOperations().Select(p => p.Operation.OperationId));
    }

    [Theory]
    [InlineData("needs-review")]
    [InlineData("hidden")]
    public void ConflictedOrHiddenLookIsExcludedWhileAcceptedEvidenceRemains(string scenario)
    {
        using var fixture = new CatalogFixture();
        fixture.Pull(1, Look(AcceptedId, Day.AddDays(-1)));
        Assert.Equal(3, fixture.Store.RecordLookWear(["W002", "W001", "W003"], Day));
        var pending = Assert.Single(fixture.Store.GetWearLookStatuses(Day, Day));
        using (var db = new SqliteConnection($"Data Source={fixture.DatabasePath};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "UPDATE wear_looks SET phase = $phase, hidden = $hidden WHERE id = $id";
            command.Parameters.AddWithValue("$phase", (int)(scenario == "needs-review" ? WearLookPhase.NeedsReview : WearLookPhase.Pending));
            command.Parameters.AddWithValue("$hidden", scenario == "hidden" ? 1 : 0);
            command.Parameters.AddWithValue("$id", pending.Look.Id.ToString("D"));
            Assert.Equal(1, command.ExecuteNonQuery());
        }

        var input = fixture.Read();

        Assert.Equal(3, input.History.Count);
        Assert.Equal(AcceptedId, Assert.Single(input.WornLooks).Id);
    }

    [Theory]
    [InlineData("rejected")]
    [InlineData("undone")]
    [InlineData("partially-undone")]
    public void RejectingOrUndoingActualUseRemovesTheOriginalLookEvidence(string transition)
    {
        using var fixture = new CatalogFixture();
        Assert.Equal(3, fixture.Store.RecordLookWear(["W002", "W001", "W003"], Day));
        Assert.Single(fixture.Read().WornLooks);

        if (transition == "rejected")
        {
            var receipts = fixture.Store.GetPendingSyncOperations().Where(p => p.Operation.Kind == SyncOperationKind.WearWithLaundry)
                .Select(p => new SyncOperationReceipt(p.Operation.OperationId, SyncApplyStatus.Rejected, 0, "laundry_target_changed")).ToArray();
            Assert.Equal(3, receipts.Length);
            fixture.Store.MarkSyncAcknowledged(receipts);
        }
        else
        {
            foreach (var id in transition == "partially-undone" ? new[] { "W001" } : new[] { "W002", "W001", "W003" })
                Assert.True(fixture.Store.RemoveWear(id, Day));
        }

        var status = Assert.Single(fixture.Store.GetWearLookStatuses(Day, Day));
        if (transition == "rejected") Assert.Equal(WearLookPhase.NeedsReview, status.Phase);
        else Assert.Equal(transition == "undone", status.Hidden);
        Assert.Empty(fixture.Read().WornLooks);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AcceptedWholeLookDoesNotRelearnAfterPartialUndoAndIndividualSameDayRewear(bool memberAlreadyWorn)
    {
        using var fixture = new CatalogFixture();
        if (memberAlreadyWorn)
        {
            Assert.True(fixture.Store.RecordWear("W002", Day));
            fixture.Clock.Advance();
        }
        Assert.Equal(memberAlreadyWorn ? 2 : 3, fixture.Store.RecordLookWear(["W001", "W002", "W003"], Day));
        var original = Assert.Single(fixture.Store.GetWearLookStatuses(Day, Day), status => status.Look.ItemIds.Count == 3).Look;
        fixture.AcceptQueuedLooks();
        Assert.Contains(fixture.Read().WornLooks, look => look.Id == original.Id);
        Assert.Equal(WearLookPhase.Accepted, fixture.Store.GetWearLookStatuses(Day, Day).Single(status => status.Look.Id == original.Id).Phase);
        Assert.True(fixture.Store.CanUndoWear("W002", Day));

        fixture.Clock.Advance();
        Assert.True(fixture.Store.RemoveWear("W002", Day));
        Assert.DoesNotContain(fixture.Read().WornLooks, look => look.Id == original.Id);
        fixture.Clock.Advance();
        Assert.True(fixture.Store.RecordWear("W002", Day));

        var calendar = fixture.Store.GetWearLooks(Day, Day);
        Assert.Equal(original.ItemIds, calendar.Single(look => look.Id == original.Id).ItemIds);
        var replacement = Assert.Single(calendar, look => look.Version == 0 && look.ItemIds.SequenceEqual(new[] { "W002" }));
        Assert.Equal(new[] { "W002" }, replacement.ItemIds);
        Assert.Equal(3, fixture.Store.GetWearHistory().Count(wear => wear.Date == Day));
        var reopened = new WardrobeStore(fixture.DatabasePath, fixture.Clock);
        reopened.Initialize();

        var input = new DesktopTodayCatalog(reopened, () => ProfileId, fixture.Clock).Read();

        Assert.DoesNotContain(input.WornLooks, look => look.Id == original.Id);
        Assert.Empty(input.WornLooks); // An individual rewear cannot supply new outfit evidence.
    }

    [Fact]
    public void PendingWholeLookWithInvalidatedOriginalSourceDoesNotLearnFromReplacementWear()
    {
        using var fixture = new CatalogFixture();
        Assert.Equal(3, fixture.Store.RecordLookWear(["W001", "W002", "W003"], Day));
        var original = Assert.Single(fixture.Store.GetWearLookStatuses(Day, Day)).Look;
        Assert.Equal(original.Id, Assert.Single(fixture.Read().WornLooks).Id);

        fixture.Store.ApplyRemoteSnapshot(new(1, [new(1, SyncEntityKind.Wear, "W002|2026-10-05", SyncOperationKind.Upsert,
            2, Now, CatalogSnapshotMapper.Serialize(new WearSnapshot("W002", Day, false, 2)))]));

        using (var db = new SqliteConnection($"Data Source={fixture.DatabasePath};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT is_current FROM wear_sources WHERE group_id = $group AND entity_id = 'W002|2026-10-05'";
            command.Parameters.AddWithValue("$group", original.Id.ToString("D"));
            Assert.Equal(0L, (long)command.ExecuteScalar()!);
        }
        Assert.Equal(WearLookPhase.Pending, Assert.Single(fixture.Store.GetWearLookStatuses(Day, Day)).Phase);
        Assert.Equal(3, fixture.Store.GetWearHistory().Count(wear => wear.Date == Day));
        Assert.Contains(fixture.Store.GetWearLooks(Day, Day), look => look.Id == original.Id);
        Assert.DoesNotContain(fixture.Read().WornLooks, look => look.Id == original.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WholeConfirmationWithAnAlreadyWornMemberDoesNotInventAnExtraSource(bool accepted)
    {
        using var fixture = new CatalogFixture();
        Assert.True(fixture.Store.RecordWear("W002", Day));
        var individual = Assert.Single(fixture.Store.GetWearLookStatuses(Day, Day));
        fixture.Clock.Advance();
        Assert.Equal(2, fixture.Store.RecordLookWear(["W001", "W002", "W003"], Day));
        var whole = Assert.Single(fixture.Store.GetWearLookStatuses(Day, Day), status => status.Look.ItemIds.Count == 3);
        Assert.Equal(2, whole.SourceOperationIds.Count);
        Assert.DoesNotContain(Assert.Single(individual.SourceOperationIds), whole.SourceOperationIds);
        if (accepted) fixture.AcceptQueuedLooks();

        var mapped = Assert.Single(fixture.Read().WornLooks, look => look.Id == whole.Look.Id);

        Assert.Equal(new[] { "W001", "W002", "W003" }, mapped.ItemIds);
        Assert.Equal(3, fixture.Store.GetWearHistory().Count(wear => wear.Date == Day));
        Assert.Equal(individual.SourceOperationIds,
            fixture.Store.GetWearLookStatuses(Day, Day).Single(status => status.Look.Id == individual.Look.Id).SourceOperationIds);
    }

    [Fact]
    public void RecommendationSnapshotUsesBoundedSqlReadsAsLookHistoryGrows()
    {
        using var fixture = new CatalogFixture();
        fixture.Pull(1, Look(AcceptedId, Day.AddDays(-1)));
        var garments = fixture.Store.GetAll();
        var single = Measure();
        for (var index = 2; index <= 32; index++)
            fixture.Pull(index, Look(Guid.Parse($"30000000-0000-4000-8000-{index:D12}"), Day.AddDays(-index)));

        var many = Measure();

        Assert.Equal(1, single.Looks);
        Assert.Equal(32, many.Looks);
        Assert.InRange(single.SqlReads, 1, 4);
        Assert.InRange(many.SqlReads, 1, 4);
        Assert.Equal(single.SqlReads, many.SqlReads);

        (int Looks, int SqlReads) Measure()
        {
            using var capture = new SqliteStatementCapture(fixture.DatabasePath);
            var context = DesktopTodayCatalog.ReadRecommendationContext(fixture.Store, garments, Day, Now);
            Assert.Empty(capture.Errors);
            Assert.True(capture.AttachedConnections > 0, "The SQL observer must attach to real store connections.");
            var queries = capture.Statements.Where(IsLookRead).ToArray();
            Assert.NotEmpty(queries);
            return (context.WornLooks.Count, queries.Length);
        }
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void ConfirmedWholeLookCanReuseAnActiveRemoteOrLegacyMemberWithoutInventingSources(bool remote,bool accepted)
    {
        using var fixture=new CatalogFixture();
        if(remote)
            fixture.Store.ApplyRemoteSnapshot(new(1,[new(1,SyncEntityKind.Wear,"W002|2026-10-05",SyncOperationKind.Upsert,
                1,Now,CatalogSnapshotMapper.Serialize(new WearSnapshot("W002",Day,false,1)))]));
        else
        {
            using var db=new SqliteConnection($"Data Source={fixture.DatabasePath};Pooling=False");
            db.Open();using var command=db.CreateCommand();
            command.CommandText="INSERT INTO wear_history(item_id,worn_date) VALUES('W002','2026-10-05')";
            Assert.Equal(1,command.ExecuteNonQuery());
        }
        Assert.Empty(fixture.Read().WornLooks);
        Assert.Equal(2,fixture.Store.RecordLookWear(["W001","W002","W003"],Day));
        var whole=Assert.Single(fixture.Store.GetWearLookStatuses(Day,Day));
        Assert.Equal(2,whole.SourceOperationIds.Count);
        if(accepted)fixture.AcceptQueuedLooks();

        var mapped=Assert.Single(fixture.Read().WornLooks);

        Assert.Equal(whole.Look.Id,mapped.Id);
        Assert.Equal(new[]{"W001","W002","W003"},mapped.ItemIds);
        Assert.Equal(2,Assert.Single(fixture.Store.GetWearLookStatuses(Day,Day)).SourceOperationIds.Count);
        Assert.Equal(3,fixture.Store.GetWearHistory().Count(w=>w.Date==Day));
    }

    [Fact]
    public void RecommendationSnapshotReadsSourceFlagsWithoutSerializedWearEnvelopes()
    {
        using var fixture = new CatalogFixture();
        Assert.Equal(3, fixture.Store.RecordLookWear(["W001", "W002", "W003"], Day));
        var original = Assert.Single(fixture.Store.GetWearLookStatuses(Day, Day)).Look;
        var garments = fixture.Store.GetAll();
        using var capture = new SqliteStatementCapture(fixture.DatabasePath);

        var context = DesktopTodayCatalog.ReadRecommendationContext(fixture.Store, garments, Day, Now);

        Assert.Equal(original.Id, Assert.Single(context.WornLooks).Id);
        Assert.Empty(capture.Errors);
        Assert.True(capture.AttachedConnections > 0);
        Assert.Contains(capture.Statements, IsLookRead);
        Assert.DoesNotContain(capture.Statements,
            sql => IsLookRead(sql) && sql.Contains("envelope_json", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(capture.Statements, sql =>
            sql.TrimStart().StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) ||
            sql.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) ||
            sql.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("future")]
    [InlineData("unknown-item")]
    [InlineData("deleted-item")]
    public void DeletedFutureOrUnknownGarmentLookCannotReplaceValidEvidence(string scenario)
    {
        using var fixture = new CatalogFixture();
        fixture.Pull(1, Look(AcceptedId, Day.AddDays(-1)));
        if (scenario == "deleted-item")
        {
            fixture.Store.Save(ClothingItem.Create("deleted", "Camisa"));
            fixture.Store.Delete("deleted");
        }
        var candidate = scenario switch
        {
            "unknown-item" => new WearLookSnapshot(CandidateId, Day, ["W001", "unknown"], null, null, 1, false),
            "deleted-item" => new WearLookSnapshot(CandidateId, Day, ["W001", "deleted"], null, null, 1, false),
            "future" => Look(CandidateId, Day.AddDays(1)),
            _ => Look(CandidateId, Day.AddDays(-2))
        };
        fixture.Pull(2, candidate);
        if (scenario == "deleted") fixture.Pull(3, candidate with { Version = 2, IsDeleted = true });

        Assert.Equal(AcceptedId, Assert.Single(fixture.Read().WornLooks).Id);
    }

    [Fact]
    public void LegacyIndividualHistoryAndSavedOutfitsDoNotManufactureLooks()
    {
        using var fixture = new CatalogFixture();
        fixture.Store.SaveOutfit("Only saved", ["W001", "W002", "W003"]);
        using (var db = new SqliteConnection($"Data Source={fixture.DatabasePath};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "INSERT INTO wear_history(item_id,worn_date) VALUES('W001','2026-10-04'),('W002','2026-10-04'),('W003','2026-10-04')";
            Assert.Equal(3, command.ExecuteNonQuery());
        }

        var input = fixture.Read();

        Assert.Equal(3, input.History.Count);
        Assert.Single(input.SavedOutfits);
        Assert.Empty(input.WornLooks);
        Assert.Empty(input.Preferences);
    }

    [Fact]
    public void NativeIndividualRecordWearDoesNotManufactureImplicitOutfitLearning()
    {
        using var fixture = new CatalogFixture();
        Assert.True(fixture.Store.RecordWear("W002", Day));
        Assert.Equal(new[] { "W002" }, Assert.Single(fixture.Store.GetWearLooks(Day, Day)).ItemIds);
        var input = fixture.Read();

        var taste = OutfitTasteProfile.Build(input.LearningWardrobe ?? input.Garments, input.Preferences, input.WornLooks, Day);

        Assert.Single(input.History);
        Assert.Empty(input.WornLooks);
        Assert.Empty(input.Preferences);
        Assert.Equal(0, taste.IndependentLookCount);
        Assert.Equal(0, taste.GarmentAffinity("W002"));
        Assert.Null(taste.Explain(["W002"]));
    }

    [Fact]
    public void ExplicitSingletonVoteRemainsSupportedWithIndividualWearHistory()
    {
        using var fixture = new CatalogFixture();
        Assert.True(fixture.Store.RecordWear("W002", Day));
        var input = fixture.Read();
        string[] singleton = ["W002"];
        var vote = new OutfitPreference(OutfitPreferenceKey.Create(singleton), singleton, OutfitPreferenceValue.Like);

        var taste = OutfitTasteProfile.Build(input.LearningWardrobe ?? input.Garments, [vote], input.WornLooks, Day);

        Assert.Equal(0, taste.ExactRank(singleton));
        Assert.Equal("Te ha gustado este conjunto.", taste.Explain(singleton));
    }

    [Fact]
    public void FingerprintTracksActualLookAdditionAndRemovalWithoutOtherCatalogChanges()
    {
        using var fixture = new CatalogFixture();
        var before = fixture.Read();
        var look = Look(AcceptedId, Day.AddDays(-1));
        fixture.Pull(1, look);
        var after = fixture.Read();

        Assert.Equal(JsonSerializer.Serialize(before.Garments), JsonSerializer.Serialize(after.Garments));
        Assert.Equal(before.History, after.History);
        Assert.Equal(before.SavedOutfits, after.SavedOutfits);
        Assert.Equal(before.Preferences, after.Preferences);
        Assert.NotEqual(before.Fingerprint, after.Fingerprint);

        fixture.Pull(2, look with { Version = 2, IsDeleted = true });
        Assert.Empty(fixture.Read().WornLooks);
        Assert.Equal(before.Fingerprint, fixture.Read().Fingerprint);
    }

    [Fact]
    public void ReopeningAnUnchangedSnapshotKeepsItsFingerprintAndDoesNotQueueWrites()
    {
        using var fixture = new CatalogFixture();
        fixture.Pull(1, Look(AcceptedId, Day.AddDays(-1)));
        var before = fixture.Read();
        var operations = fixture.Store.GetPendingSyncOperations().Select(p => p.Operation.OperationId).ToArray();
        var reopened = new WardrobeStore(fixture.DatabasePath, new FixedClock());
        reopened.Initialize();

        var after = new DesktopTodayCatalog(reopened, () => ProfileId, new FixedClock()).Read();

        Assert.Equal(before.Fingerprint, after.Fingerprint);
        Assert.Equal(AcceptedId, Assert.Single(after.WornLooks).Id);
        Assert.Equal(operations, reopened.GetPendingSyncOperations().Select(p => p.Operation.OperationId));
    }

    private static WearLookSnapshot Look(Guid id, DateOnly day)
        => new(id, day, ["W002", "W001", "W003"], "captured-outfit", "Captured before editing", 1, false);

    private sealed class CatalogFixture : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "wardrobe-adaptive-context-" + Guid.NewGuid().ToString("N"));
        public CatalogFixture()
        {
            Directory.CreateDirectory(_root);
            Store = new WardrobeStore(DatabasePath, Clock);
            Store.Initialize();
            Store.Save(ClothingItem.Create("W001", "Camisa"));
            Store.Save(ClothingItem.Create("W002", "Chino"));
            Store.Save(ClothingItem.Create("W003", "Zapatillas"));
        }

        public string DatabasePath => Path.Combine(_root, "wardrobe.db");
        public WardrobeStore Store { get; }
        public FixedClock Clock { get; } = new();
        public TodayCatalogInput Read() => new DesktopTodayCatalog(Store, () => ProfileId, Clock).Read();
        public void Pull(long revision, WearLookSnapshot look)
            => Store.ApplyRemoteSnapshot(new(revision, [new(revision, SyncEntityKind.WearLook, look.Id.ToString("D"),
                look.IsDeleted ? SyncOperationKind.Delete : SyncOperationKind.Upsert, look.Version, Now,
                CatalogSnapshotMapper.Serialize(look))]));

        public void AcceptQueuedLooks()
        {
            var operations = Store.GetPendingSyncOperations().Select(p => p.Operation)
                .Where(op => op.Kind == SyncOperationKind.WearWithLaundry).ToArray();
            Assert.NotEmpty(operations);
            var changes = new List<SyncChange>();
            var receipts = new List<SyncOperationReceipt>();
            var looks = new Dictionary<Guid, WearLookSnapshot>();
            var revision = Store.GetLocalSyncState().Cursor;
            foreach (var operation in operations)
            {
                var envelope = CatalogSnapshotMapper.Deserialize<WearWithLaundrySnapshot>(operation.PayloadJson);
                Assert.NotNull(envelope.Look);
                looks[envelope.Look.Id] = envelope.Look;
                var wear = envelope.Wear with { Version = operation.BaseVersion + 1 };
                receipts.Add(new(operation.OperationId, SyncApplyStatus.Applied, ++revision, null));
                changes.Add(new(revision, SyncEntityKind.Wear, operation.EntityId, SyncOperationKind.Upsert, wear.Version, Now,
                    CatalogSnapshotMapper.Serialize(wear)));
            }
            foreach (var captured in looks.Values)
            {
                var look = captured with { Version = 1 };
                changes.Add(new(++revision, SyncEntityKind.WearLook, look.Id.ToString("D"), SyncOperationKind.Upsert, 1, Now,
                    CatalogSnapshotMapper.Serialize(look)));
            }
            Store.MarkSyncAcknowledged(receipts);
            Store.ApplyRemoteSnapshot(new(revision, changes));
        }

        public void Dispose()
        {
            var root = Path.GetFullPath(_root);
            var temporary = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!root.StartsWith(temporary, StringComparison.OrdinalIgnoreCase) ||
                !Path.GetFileName(root).StartsWith("wardrobe-adaptive-context-", StringComparison.Ordinal))
                throw new InvalidOperationException("Only the synthetic fixture directory may be removed.");
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        private DateTimeOffset _now = Now;
        public void Advance() => _now = _now.AddSeconds(1);
        public override DateTimeOffset GetUtcNow() => _now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static bool IsLookRead(string sql)
        => (sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) ||
            sql.TrimStart().StartsWith("WITH", StringComparison.OrdinalIgnoreCase)) &&
            (sql.Contains("wear_looks", StringComparison.OrdinalIgnoreCase) ||
             sql.Contains("wear_look_items", StringComparison.OrdinalIgnoreCase) ||
             sql.Contains("wear_sources", StringComparison.OrdinalIgnoreCase));

    // Observe actual executions, rather than timing or counting source-code calls.
    // SQLite invokes auto-extension callbacks for new connections; only this fixture's
    // file is traced. The registration is removed and borrowed handles are detached on disposal.
    private sealed class SqliteStatementCapture : IDisposable
    {
        private readonly string _path;
        private readonly OpenCallback _onOpen;
        private readonly TraceCallback _onTrace;
        private readonly nint _openPointer;
        private readonly nint _tracePointer;
        private readonly ConcurrentDictionary<nint, byte> _active = new();
        private int _connections;
        private int _disposed;
        public ConcurrentQueue<string> Statements { get; } = new();
        public ConcurrentQueue<Exception> Errors { get; } = new();
        public int AttachedConnections => Volatile.Read(ref _connections);

        public SqliteStatementCapture(string path)
        {
            _path = Path.GetFullPath(path);
            _onOpen = OnOpen;
            _onTrace = OnTrace;
            _openPointer = Marshal.GetFunctionPointerForDelegate(_onOpen);
            _tracePointer = Marshal.GetFunctionPointerForDelegate(_onTrace);
            var result = Native.AutoExtension(_openPointer);
            if (result != 0) throw new InvalidOperationException($"SQLite trace registration failed: {result}.");
        }

        private int OnOpen(nint db, nint error, nint api)
        {
            try
            {
                var path = Marshal.PtrToStringUTF8(Native.DatabaseFilename(db, "main"));
                var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                if (string.IsNullOrEmpty(path) || !string.Equals(Path.GetFullPath(path), _path, comparison)) return 0;
                var result = Native.Trace(db, 0x01 | 0x08, _tracePointer, 0);
                if (result != 0) Errors.Enqueue(new InvalidOperationException($"SQLite trace hook failed: {result}."));
                else { _active[db] = 0; Interlocked.Increment(ref _connections); }
            }
            catch (Exception exception) { Errors.Enqueue(exception); }
            return 0; // Managed exceptions must never cross a native callback boundary.
        }

        private int OnTrace(uint kind, nint context, nint statement, nint text)
        {
            try
            {
                if (kind == 0x08) _active.TryRemove(statement, out _);
                else if (kind == 0x01 && Marshal.PtrToStringUTF8(text) is { } sql) Statements.Enqueue(sql);
            }
            catch (Exception exception) { Errors.Enqueue(exception); }
            return 0;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            Native.CancelAutoExtension(_openPointer);
            foreach (var db in _active.Keys) Native.Trace(db, 0, 0, 0);
            _active.Clear();
            GC.KeepAlive(_onOpen);
            GC.KeepAlive(_onTrace);
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int OpenCallback(nint db, nint error, nint api);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int TraceCallback(uint kind, nint context, nint statement, nint text);

        private static class Native
        {
            [DllImport("e_sqlite3", EntryPoint = "sqlite3_auto_extension", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int AutoExtension(nint entryPoint);
            [DllImport("e_sqlite3", EntryPoint = "sqlite3_cancel_auto_extension", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int CancelAutoExtension(nint entryPoint);
            [DllImport("e_sqlite3", EntryPoint = "sqlite3_trace_v2", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern int Trace(nint db, uint mask, nint callback, nint context);
            [DllImport("e_sqlite3", EntryPoint = "sqlite3_db_filename", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
            internal static extern nint DatabaseFilename(nint db, [MarshalAs(UnmanagedType.LPUTF8Str)] string database);
        }
    }
}
