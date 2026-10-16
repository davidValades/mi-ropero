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

public sealed class OutfitPreferencePostgresTests
{
    [Fact]
    public async Task MigratedPreferencesDenyDirectClientReadsAndWrites()
    {
        await using var f = await PostgresLaundryFixture.CreateAsync(useMigrations: true);
        await using var db = f.CreateContext();
        await db.Database.OpenConnectionAsync();
        var connection = (Npgsql.NpgsqlConnection)db.Database.GetDbConnection();
        await using (var check = new Npgsql.NpgsqlCommand("SELECT relrowsecurity FROM pg_class WHERE oid='public.\"OutfitPreferences\"'::regclass", connection))
            Assert.True((bool)(await check.ExecuteScalarAsync())!);
        var key = OutfitPreferenceKey.Create(["W1"]);
        db.OutfitPreferences.Add(new() { OwnerId = f.OwnerId, Key = key, Version = 1,
            PayloadJson = JsonSerializer.Serialize(new OutfitPreferenceSnapshot(key, ["W1"], OutfitPreferenceValue.Like, false, 1)) });
        await db.SaveChangesAsync();
        Assert.Single(await db.OutfitPreferences.ToListAsync()); // Server owner retains access.
        var role = "wardrobe_rls_" + Guid.NewGuid().ToString("N");
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE ROLE {role} NOLOGIN; GRANT USAGE ON SCHEMA public TO {role}; GRANT SELECT,INSERT,UPDATE,DELETE ON public.\"OutfitPreferences\" TO {role}; SET ROLE {role};";
        await command.ExecuteNonQueryAsync();
        try
        {
            command.CommandText = "SELECT COUNT(*) FROM public.\"OutfitPreferences\"";
            Assert.Equal(0L, await command.ExecuteScalarAsync());
            command.CommandText = "INSERT INTO public.\"OutfitPreferences\" (\"OwnerId\",\"Key\",\"PayloadJson\",\"Version\") VALUES (@owner,'not-owned','{}',1)";
            command.Parameters.AddWithValue("owner", Guid.NewGuid());
            var denied = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal("42501", denied.SqlState);
            command.Parameters.Clear();
            command.CommandText = "UPDATE public.\"OutfitPreferences\" SET \"Version\"=99";
            Assert.Equal(0, await command.ExecuteNonQueryAsync());
            command.CommandText = "DELETE FROM public.\"OutfitPreferences\"";
            Assert.Equal(0, await command.ExecuteNonQueryAsync());
        }
        finally
        {
            command.CommandText = $"RESET ROLE; REVOKE ALL ON public.\"OutfitPreferences\" FROM {role}; REVOKE USAGE ON SCHEMA public FROM {role}; DROP ROLE {role};";
            await command.ExecuteNonQueryAsync();
        }
        Assert.Equal(1, (await db.OutfitPreferences.AsNoTracking().SingleAsync()).Version);
    }

    [Fact]
    public async Task ConcurrentReactionsHaveOneWinnerAndStaleReviewAfterRetry()
    {
        await using var f = await PostgresLaundryFixture.CreateAsync();
        var key = OutfitPreferenceKey.Create(["W1"]);
        await using (var seed = f.CreateContext())
        {
            var garment = new GarmentSnapshot("W1", "Camisa", null, null, null, "L", null, null,
                null, null, null, null, null, null, null, Condition.New, Availability.Available, SleeveLength.Long,
                null, false, null, 1, []);
            seed.EntityStates.Add(new() { OwnerId = f.OwnerId, EntityKind = SyncEntityKind.Garment, EntityId = "W1",
                Version = 1, PayloadJson = JsonSerializer.Serialize(garment) });
            await seed.SaveChangesAsync();
        }
        var barrier = new PreferenceSaveBarrier();
        SyncPushRequest Request(OutfitPreferenceValue value) => new([new(Guid.NewGuid(), f.DeviceId,
            SyncEntityKind.OutfitPreference, key, SyncOperationKind.Upsert, 0, PostgresLaundryFixture.Now,
            JsonSerializer.Serialize(new OutfitPreferenceSnapshot(key, ["W1"], value, false, 0)))]) { RecommendationProtocol = 1 };
        async Task<SyncOperationReceipt> Push(SyncPushRequest request)
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await using var db = attempt == 0 ? f.CreateContext(barrier) : f.CreateContext();
                try { return (await new SyncApplicationService(db, new FixedLaundryClock(), new InMemoryBlobStore())
                    .PushAsync(f.OwnerId, f.DeviceId, request, default)).Single(); }
                catch (SyncWriteContentionException) when (attempt < 4) { }
            }
            throw new InvalidOperationException("Retry exhausted.");
        }
        var results = await Task.WhenAll(Push(Request(OutfitPreferenceValue.Like)), Push(Request(OutfitPreferenceValue.Dislike)));
        Assert.Single(results, r => r.Status == SyncApplyStatus.Applied);
        Assert.Single(results, r => r.Status == SyncApplyStatus.Rejected && r.Detail == "conflict_lost");
        await using var verify = f.CreateContext();
        var stored = await verify.OutfitPreferences.SingleAsync();
        Assert.Equal(f.OwnerId, stored.OwnerId); Assert.Equal(1, stored.Version);
        Assert.Equal(1, await verify.SyncRevisions.CountAsync(r => r.EntityKind == SyncEntityKind.OutfitPreference));
    }

    private sealed class PreferenceSaveBarrier : SaveChangesInterceptor
    {
        private int _arrivals;
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (data.Context!.ChangeTracker.Entries<OutfitPreferenceEntity>().Any(e => e.State == EntityState.Added))
            {
                if (Interlocked.Increment(ref _arrivals) == 2) _ready.TrySetResult();
                await _ready.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
            return result;
        }
    }
}
