using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Postgres.Tests;

public sealed class BrandConcurrencyTests
{
    [Fact]
    public async Task ConcurrentOfflineCreationConvergesAfterRetryAndKeepsBothGarments()
    {
        await using var f = await PostgresLaundryFixture.CreateAsync();
        var barrier = new BrandSaveBarrier();
        SyncPushRequest Request(string garmentId)
        {
            var id = Guid.NewGuid();
            var brand = new BrandSnapshot(id, "Marca Compartida", "marcacompartida", [], 0);
            var operation = new SyncOperation(Guid.NewGuid(), f.DeviceId, SyncEntityKind.Brand, id.ToString("D"),
                SyncOperationKind.Upsert, 0, PostgresLaundryFixture.Now, JsonSerializer.Serialize(new BrandWriteSnapshot(brand), JsonSerializerOptions.Web));
            var garment = new GarmentSnapshot(garmentId, "Camisa", null, brand.DisplayName, null, "L", null, null,
                null, null, null, null, null, null, null, Wardrobe.Domain.Condition.New,
                Wardrobe.Domain.Availability.Available, Wardrobe.Domain.SleeveLength.Long, null, false, null, 0, [],
                BrandId: id, BrandSelectionProtocol: 1);
            return new([operation, new(Guid.NewGuid(), f.DeviceId, SyncEntityKind.Garment, garmentId,
                SyncOperationKind.Upsert, 0, PostgresLaundryFixture.Now.AddSeconds(1), JsonSerializer.Serialize(garment, JsonSerializerOptions.Web))]) { BrandCatalogProtocol = 1 };
        }
        async Task<IReadOnlyList<SyncOperationReceipt>> PushWithRetry(SyncPushRequest request)
        {
            for (var attempt = 0; attempt < 5; attempt++)
            {
                await using var db = attempt == 0 ? f.CreateContext(barrier) : f.CreateContext();
                try { return await new SyncApplicationService(db, new FixedLaundryClock(), new InMemoryBlobStore()).PushAsync(f.OwnerId, f.DeviceId, request, default); }
                catch (SyncWriteContentionException) when (attempt < 4) { }
            }
            throw new InvalidOperationException("Retry exhausted.");
        }
        var results = await Task.WhenAll(PushWithRetry(Request("BR001")), PushWithRetry(Request("BR002")));
        Assert.All(results.SelectMany(r => r), r => Assert.Equal(SyncApplyStatus.Applied, r.Status));
        await using var verify = f.CreateContext();
        Assert.Equal(1, await verify.Brands.CountAsync(b => b.OwnerId == f.OwnerId && b.MergedIntoId == null));
        var garments = await verify.EntityStates.Where(s => s.OwnerId == f.OwnerId && s.EntityKind == SyncEntityKind.Garment).ToListAsync();
        Assert.Equal(2, garments.Count);
        var references = garments.Select(s => JsonSerializer.Deserialize<GarmentSnapshot>(s.PayloadJson, JsonSerializerOptions.Web)!.BrandId).ToArray();
        Assert.NotNull(references[0]); Assert.Equal(references[0], references[1]);
    }

    private sealed class BrandSaveBarrier : SaveChangesInterceptor
    {
        private int _arrivals;
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (data.Context!.ChangeTracker.Entries<BrandEntity>().Any(e => e.State == EntityState.Added))
            {
                if (Interlocked.Increment(ref _arrivals) == 2) _ready.TrySetResult();
                await _ready.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
            return result;
        }
    }
}
