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

public sealed class OutfitLaundryConcurrencyTests
{
    [Fact]
    public async Task ConcurrentGroupsOnlyOneCanWin()
    {
        await using var f = await PostgresLaundryFixture.CreateAsync();
        await Seed(f);
        var barrier = new FirstWearSaveBarrier();
        async Task<string> Push()
        {
            await using var db = f.CreateContext(barrier);
            try
            {
                var result = await Service(db).PushAsync(f.OwnerId, f.DeviceId, new(Group(f.DeviceId)), default);
                return result.All(r => r.Status == SyncApplyStatus.Applied) ? "applied" : "rejected";
            }
            catch (SyncWriteContentionException) { return "contention"; }
        }
        var results = await Task.WhenAll(Push(), Push());
        Assert.Single(results, r => r == "applied");
        Assert.Contains(results, r => r is "rejected" or "contention");
        await using var verify = f.CreateContext();
        Assert.Equal(2, await verify.EntityStates.CountAsync(s => s.EntityKind == SyncEntityKind.Wear && !s.IsDeleted));
        var garments = await verify.EntityStates.Where(s => s.EntityKind == SyncEntityKind.Garment).ToListAsync();
        Assert.All(garments, s => Assert.NotNull(JsonSerializer.Deserialize<GarmentSnapshot>(s.PayloadJson, JsonSerializerOptions.Web)!.Laundry));
    }

    [Fact]
    public async Task GroupFaultRollsBackEveryWearAndHold()
    {
        await using var f = await PostgresLaundryFixture.CreateAsync();
        await Seed(f);
        await using (var db = f.CreateContext(new FailSecondGarmentSave()))
            await Assert.ThrowsAsync<InjectedSaveFailure>(() => Service(db).PushAsync(f.OwnerId, f.DeviceId, new(Group(f.DeviceId)), default));
        await using var verify = f.CreateContext();
        Assert.Equal(0, await verify.EntityStates.CountAsync(s => s.EntityKind == SyncEntityKind.Wear));
        var garments = await verify.EntityStates.Where(s => s.EntityKind == SyncEntityKind.Garment).ToListAsync();
        Assert.All(garments, s => Assert.Null(JsonSerializer.Deserialize<GarmentSnapshot>(s.PayloadJson, JsonSerializerOptions.Web)!.Laundry));
        Assert.Equal(2, await verify.SyncOperations.CountAsync());
    }

    [Fact]
    public async Task ExpiryAndManualRepairNeverLoseRepair()
    {
        await using var f = await PostgresLaundryFixture.CreateAsync();
        await Seed(f);
        var clock = new FixedLaundryClock();
        await using (var db = f.CreateContext())
        {
            await Service(db, clock).PushAsync(f.OwnerId, f.DeviceId, new(Group(f.DeviceId)), default);
            var state = await db.EntityStates.SingleAsync(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == "W001");
            var item = JsonSerializer.Deserialize<GarmentSnapshot>(state.PayloadJson, JsonSerializerOptions.Web)!;
            var operation = new SyncOperation(Guid.NewGuid(), f.DeviceId, SyncEntityKind.Garment, "W001", SyncOperationKind.SetLaundryAvailability,
                state.Version, clock.UtcNow, JsonSerializer.Serialize(new SetLaundryAvailabilitySnapshot("W001", item.Laundry!.Id, Availability.Repair), JsonSerializerOptions.Web));
            var result = await Service(db, clock).PushAsync(f.OwnerId, f.DeviceId, new([operation]), default);
            Assert.Equal(SyncApplyStatus.Applied, Assert.Single(result).Status);
        }
        clock.UtcNow = PostgresLaundryFixture.Now.AddHours(96);
        await using var verify = f.CreateContext();
        await Service(verify, clock).PullAsync(f.OwnerId, 0, default);
        var repaired = JsonSerializer.Deserialize<GarmentSnapshot>((await verify.EntityStates.SingleAsync(s => s.EntityKind == SyncEntityKind.Garment && s.EntityId == "W001")).PayloadJson, JsonSerializerOptions.Web)!;
        Assert.Equal(Availability.Repair, repaired.Availability);
        Assert.Null(repaired.Laundry);
    }

    private static SyncApplicationService Service(WardrobeDbContext db, FixedLaundryClock? clock = null) => new(db, clock ?? new(), new InMemoryBlobStore());

    private static async Task Seed(PostgresLaundryFixture f)
    {
        await using var db = f.CreateContext();
        var ops = new[] { "W001", "W002" }.Select(id => new SyncOperation(Guid.NewGuid(), f.DeviceId,
            SyncEntityKind.Garment, id, SyncOperationKind.Upsert, 0, PostgresLaundryFixture.Now,
            JsonSerializer.Serialize(new GarmentSnapshot(id, "Camisa", null, null, null, "L", null, null, "Blanco",
                ColorFamily.White, null, null, null, null, null, Condition.New, Availability.Available,
                SleeveLength.Long, null, false, null, 0, []), JsonSerializerOptions.Web))).ToArray();
        var result = await Service(db).PushAsync(f.OwnerId, f.DeviceId, new(ops), default);
        Assert.All(result, r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
    }

    private static SyncOperation[] Group(Guid device)
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() }.OrderBy(id => id.ToString("N"), StringComparer.Ordinal).ToArray();
        var groupId = Guid.NewGuid();
        return ids.Select((id, i) =>
        {
            var item = $"W00{i + 1}";
            return new SyncOperation(id, device, SyncEntityKind.Wear, $"{item}|2026-10-08", SyncOperationKind.WearWithLaundry, 0,
                PostgresLaundryFixture.Now, JsonSerializer.Serialize(new WearWithLaundrySnapshot(new(item, new(2026, 10, 8), false, 0),
                    groupId, ids, 1, PostgresLaundryFixture.Now, PostgresLaundryFixture.Now.AddHours(96)), JsonSerializerOptions.Web));
        }).ToArray();
    }

    private sealed class FirstWearSaveBarrier : SaveChangesInterceptor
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

    private sealed class FailSecondGarmentSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (data.Context!.ChangeTracker.Entries<EntityStateEntity>().Any(e => e.State == EntityState.Modified && e.Entity.EntityKind == SyncEntityKind.Garment && e.Entity.EntityId == "W002"))
                throw new InjectedSaveFailure();
            return ValueTask.FromResult(result);
        }
    }
    private sealed class InjectedSaveFailure : Exception;
}
