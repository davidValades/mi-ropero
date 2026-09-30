using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class StorageModelTests
{
    [Fact]
    public async Task OperationIdIsUniqueAcrossDevices()
    {
        await using var fixture = await ApiDbFixture.CreateAsync();
        var operationId = Guid.Parse("11111111-1111-1111-1111-111111111111");

        fixture.Db.SyncOperations.Add(new SyncOperationEntity
        {
            OperationId = operationId,
            DeviceId = Guid.Parse("22222222-2222-2222-2222-222222222222")
        });
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        fixture.Db.SyncOperations.Add(new SyncOperationEntity
        {
            OperationId = operationId,
            DeviceId = Guid.Parse("33333333-3333-3333-3333-333333333333")
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task EntityStateIsUniquePerEntityKindAndIdentifier()
    {
        await using var fixture = await ApiDbFixture.CreateAsync();
        fixture.Db.EntityStates.Add(new EntityStateEntity
        {
            EntityKind = SyncEntityKind.Garment,
            EntityId = "W001",
            Version = 1,
            PayloadJson = "{\"id\":\"W001\"}"
        });
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        fixture.Db.EntityStates.Add(new EntityStateEntity
        {
            EntityKind = SyncEntityKind.Garment,
            EntityId = "W001",
            Version = 2,
            PayloadJson = "{\"id\":\"W001\",\"brand\":\"Prueba\"}"
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => fixture.Db.SaveChangesAsync());
    }

    [Fact]
    public async Task IdenticalMediaChecksumCanRemainPrivateToDifferentOwners()
    {
        await using var fixture = await ApiDbFixture.CreateAsync();
        const string sha256 = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        fixture.Db.MediaObjects.Add(new MediaObjectEntity
        {
            OwnerId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Sha256 = sha256,
            ContentType = "image/jpeg",
            Bytes = 42
        });
        await fixture.Db.SaveChangesAsync();
        fixture.Db.ChangeTracker.Clear();

        fixture.Db.MediaObjects.Add(new MediaObjectEntity
        {
            OwnerId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Sha256 = sha256,
            ContentType = "image/jpeg",
            Bytes = 42
        });
        await fixture.Db.SaveChangesAsync();

        Assert.Equal(2, await fixture.Db.MediaObjects.CountAsync());
    }
}
