using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Postgres.Tests;

public sealed class WearLookConcurrencyTests
{
    [Fact]
    public async Task OpposingGroupsCommitOnlyWinnerLookAndReplayIsReadOnly()
    {
        await using var f = await PostgresLaundryFixture.CreateAsync();
        await Seed(f);
        var a = Group(f.DeviceId);
        var b = Group(f.DeviceId).Reverse().ToArray();
        var barrier = new FirstWearBarrier();
        async Task<IReadOnlyList<SyncOperationReceipt>?> Push(SyncOperation[] ops)
        {
            await using var db = f.CreateContext(barrier);
            try { return await Service(db).PushAsync(f.OwnerId, f.DeviceId, new(ops), default); }
            catch (SyncWriteContentionException) { return null; }
        }
        var results = await Task.WhenAll(Push(a), Push(b));
        var winner = Assert.Single(results.Select((r, i) => (r, i)), x => x.r is not null && x.r.All(r => r.Status == SyncApplyStatus.Applied));
        var ops = winner.i == 0 ? a : b;
        await using var verify = f.CreateContext();
        var look = Assert.Single(await verify.EntityStates.Where(s => s.EntityKind == SyncEntityKind.WearLook).ToListAsync());
        Assert.Equal(Envelope(ops[0]).GroupId.ToString("D"), look.EntityId);
        Assert.Equal(2, await verify.EntityStates.CountAsync(s => s.EntityKind == SyncEntityKind.Wear && !s.IsDeleted));
        Assert.Equal(4, await verify.SyncOperations.CountAsync());
        var count = await verify.SyncRevisions.CountAsync();
        Assert.Equal(winner.r, await Service(verify).PushAsync(f.OwnerId, f.DeviceId, new(ops), default));
        Assert.Equal(count, await verify.SyncRevisions.CountAsync());
        Assert.Single(await verify.SyncRevisions.Where(r => r.EntityKind == SyncEntityKind.WearLook).ToListAsync());
    }

    [Fact]
    public async Task MalformedCompanionRejectsWholeGroupButFollowingOperationCommits()
    {
        await using var f = await PostgresLaundryFixture.CreateAsync();
        await Seed(f);
        var ops = Group(f.DeviceId);
        var p = Envelope(ops[1]);
        ops[1] = ops[1] with { PayloadJson = JsonSerializer.Serialize(p with { Look = p.Look! with { SourceOutfitName = "Mismatch" } }, JsonSerializerOptions.Web) };
        await using (var db = f.CreateContext())
        {
            var result = await Service(db).PushAsync(f.OwnerId, f.DeviceId, new([..ops, Garment(f.DeviceId, "W003")]), default);
            Assert.All(result.Take(2), r => Assert.Equal(SyncApplyStatus.Rejected, r.Status));
            Assert.Equal(SyncApplyStatus.Applied, result[2].Status);
        }
        await using var verify = f.CreateContext();
        Assert.Equal(0, await verify.EntityStates.CountAsync(s => s.EntityKind == SyncEntityKind.Wear || s.EntityKind == SyncEntityKind.WearLook));
        Assert.Equal(3, await verify.SyncRevisions.CountAsync());
        var items = await verify.EntityStates.Where(s => s.EntityKind == SyncEntityKind.Garment).ToListAsync();
        Assert.All(items, s => Assert.Null(JsonSerializer.Deserialize<GarmentSnapshot>(s.PayloadJson, JsonSerializerOptions.Web)!.Laundry));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CompanionSaveFailureRollsBackWearAndLaundryIncludingUndo(bool undo)
    {
        await using var f = await PostgresLaundryFixture.CreateAsync();
        await Seed(f);
        var ops = Group(f.DeviceId);
        if (undo)
        {
            await using var seed = f.CreateContext();
            await Service(seed).PushAsync(f.OwnerId, f.DeviceId, new(ops), default);
            await Service(seed).PushAsync(f.OwnerId, f.DeviceId, new([Undo(f.DeviceId, ops[0])]), default);
        }
        long count;
        await using (var before = f.CreateContext()) count = await before.SyncRevisions.CountAsync();
        await using (var db = f.CreateContext(new FailLookSave()))
            await Assert.ThrowsAsync<InjectedFailure>(() => Service(db).PushAsync(f.OwnerId, f.DeviceId, new(undo ? [Undo(f.DeviceId, ops[1])] : ops), default));
        await using var verify = f.CreateContext();
        Assert.Equal(count, await verify.SyncRevisions.CountAsync());
        if (undo)
        {
            Assert.False((await verify.EntityStates.SingleAsync(s => s.EntityKind == SyncEntityKind.Wear && s.EntityId == ops[1].EntityId)).IsDeleted);
            Assert.False((await verify.EntityStates.SingleAsync(s => s.EntityKind == SyncEntityKind.WearLook)).IsDeleted);
            var garment = JsonSerializer.Deserialize<GarmentSnapshot>((await verify.EntityStates.SingleAsync(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == "W002")).PayloadJson, JsonSerializerOptions.Web)!;
            Assert.Equal(ops[1].OperationId, garment.Laundry!.SourceWearOperationId);
        }
        else
        {
            Assert.Equal(0, await verify.EntityStates.CountAsync(s => s.EntityKind == SyncEntityKind.Wear || s.EntityKind == SyncEntityKind.WearLook));
            Assert.Equal(2, await verify.SyncOperations.CountAsync());
            Assert.All(await verify.EntityStates.ToListAsync(), s => Assert.Null(JsonSerializer.Deserialize<GarmentSnapshot>(s.PayloadJson, JsonSerializerOptions.Web)!.Laundry));
        }
    }

    private static SyncApplicationService Service(WardrobeDbContext db) => new(db, new FixedLaundryClock(), new InMemoryBlobStore());
    private static async Task Seed(PostgresLaundryFixture f)
    {
        await using var db = f.CreateContext();
        Assert.All(await Service(db).PushAsync(f.OwnerId, f.DeviceId, new([Garment(f.DeviceId, "W001"), Garment(f.DeviceId, "W002")]), default), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
    }
    private static SyncOperation Garment(Guid device, string id) => new(Guid.NewGuid(), device, SyncEntityKind.Garment, id, SyncOperationKind.Upsert, 0,
        PostgresLaundryFixture.Now, JsonSerializer.Serialize(new GarmentSnapshot(id, "Camisa", null, null, null, "L", null, null, "Blanco", ColorFamily.White,
            null, null, null, null, null, Condition.New, Availability.Available, SleeveLength.Long, null, false, null, 0, []), JsonSerializerOptions.Web));
    private static WearWithLaundrySnapshot Envelope(SyncOperation op) => JsonSerializer.Deserialize<WearWithLaundrySnapshot>(op.PayloadJson, JsonSerializerOptions.Web)!;
    private static SyncOperation[] Group(Guid device)
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }.OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        var group = Guid.NewGuid();
        return ids.Select((id, i) => new SyncOperation(id, device, SyncEntityKind.Wear, $"W00{i + 1}|2026-10-08", SyncOperationKind.WearWithLaundry, 0,
            PostgresLaundryFixture.Now, JsonSerializer.Serialize(new WearWithLaundrySnapshot(new($"W00{i + 1}", new(2026, 10, 8), false, 0), group, ids,
                1, PostgresLaundryFixture.Now, PostgresLaundryFixture.Now.AddHours(96)) { Look = new(group, new(2026, 10, 8), ["W002", "W001"], null, "History", 0, false) }, JsonSerializerOptions.Web))).ToArray();
    }
    private static SyncOperation Undo(Guid device, SyncOperation source) => new(Guid.NewGuid(), device, SyncEntityKind.Wear, source.EntityId, SyncOperationKind.UndoWear,
        1, PostgresLaundryFixture.Now, JsonSerializer.Serialize(new WearUndoSnapshot(Envelope(source).Wear.ItemId, new(2026, 10, 8), source.OperationId), JsonSerializerOptions.Web));
    private sealed class FirstWearBarrier : SaveChangesInterceptor
    {
        private int _arrivals;
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (data.Context!.ChangeTracker.Entries<EntityStateEntity>().Any(e => e.State == EntityState.Added && e.Entity.EntityKind == SyncEntityKind.Wear && e.Entity.EntityId.StartsWith("W001|", StringComparison.Ordinal)))
            {
                if (Interlocked.Increment(ref _arrivals) == 2) _ready.TrySetResult();
                await _ready.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
            }
            return result;
        }
    }
    private sealed class FailLookSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (data.Context!.ChangeTracker.Entries<EntityStateEntity>().Any(e => e.Entity.EntityKind == SyncEntityKind.WearLook && e.State is EntityState.Added or EntityState.Modified)) throw new InjectedFailure();
            return ValueTask.FromResult(result);
        }
    }
    private sealed class InjectedFailure : Exception;
}
