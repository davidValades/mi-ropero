using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class BrandContentionTests
{
    [Theory]
    [InlineData("PK_BrandKeys")]
    [InlineData("PK_Brands")]
    public async Task BrandUniquenessRaceRequestsRetryAndRollsBackEveryChange(string constraint)
    {
        await using var fixture = await ApiDbFixture.CreateAsync(new FailBrandWrite(constraint));
        var owner = Guid.NewGuid(); var device = Guid.NewGuid(); var now = DateTimeOffset.UtcNow;
        fixture.Db.Owners.Add(new() { Id = owner, CreatedAtUtc = now });
        fixture.Db.Devices.Add(new() { Id = device, OwnerId = owner, Name = "Test", CreatedAtUtc = now });
        await fixture.Db.SaveChangesAsync();
        var brand = new BrandSnapshot(Guid.NewGuid(), "Mi Marca", "mimarca", [], 0);
        var op = new SyncOperation(Guid.NewGuid(), device, SyncEntityKind.Brand, brand.Id.ToString("D"),
            SyncOperationKind.Upsert, 0, now, JsonSerializer.Serialize(new BrandWriteSnapshot(brand), JsonSerializerOptions.Web));
        var service = new SyncApplicationService(fixture.Db, new MutableClock(now), new InMemoryBlobStore());
        await Assert.ThrowsAsync<SyncWriteContentionException>(() => service.PushAsync(owner, device,
            new([op]) { BrandCatalogProtocol = 1 }, default));
        Assert.Empty(fixture.Db.ChangeTracker.Entries());
        Assert.Equal(0, await fixture.Db.Brands.CountAsync());
        Assert.Equal(0, await fixture.Db.SyncRevisions.CountAsync());
    }

    private sealed class FailBrandWrite(string constraint) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<BrandKeyEntity>().Any(e => e.State == EntityState.Added))
                throw new DbUpdateException("Synthetic uniqueness conflict", new PostgresException("duplicate", "ERROR", "ERROR",
                    PostgresErrorCodes.UniqueViolation, constraintName: constraint));
            return ValueTask.FromResult(result);
        }
    }
}
