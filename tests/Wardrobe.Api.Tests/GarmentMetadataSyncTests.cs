using System.Text.Json;
using Wardrobe.Api.Application;
using Wardrobe.Contracts;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Api.Tests;
public class GarmentMetadataSyncTests
{
    [Fact]
    public async Task NewerOfflineMetadataCannotReplaceRemotePhotosButIntentionalPhotoUpdateStillWorks()
    {
        await using var h=await Fakes.GarmentSyncHarness.CreateAsync(new DateTimeOffset(2026,10,5,10,0,0,TimeSpan.Zero));
        var sha=new string('a',64); h.Blobs.Add(h.OwnerId,sha,new byte[12]);
        var oldPhoto=SyncFixtures.FrontPhoto(sha); var newPhoto=oldPhoto with {RelativePath="W001/updated.jpg"};
        var first=SyncFixtures.GarmentOperation(h.DeviceId,Guid.NewGuid(),photos:[oldPhoto],changedAt:h.Clock.UtcNow);
        var original=JsonSerializer.Deserialize<GarmentSnapshot>(first.PayloadJson)!;
        Assert.Equal(SyncApplyStatus.Applied,(await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([first]),default)).Single().Status);
        var remote=first with {OperationId=Guid.NewGuid(),BaseVersion=1,ClientChangedAtUtc=h.Clock.UtcNow.AddMinutes(1),PayloadJson=JsonSerializer.Serialize(original with {Photos=[newPhoto]})};
        Assert.Equal(SyncApplyStatus.Applied,(await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([remote]),default)).Single().Status);
        var metadata=first with {OperationId=Guid.NewGuid(),BaseVersion=1,ClientChangedAtUtc=h.Clock.UtcNow.AddMinutes(2),PayloadJson=JsonSerializer.Serialize(original with {Size="XL"})};
        var rejected = (await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([metadata]),default)).Single();
        Assert.Equal(SyncApplyStatus.Rejected, rejected.Status);
        Assert.Equal("conflict_lost", rejected.Detail);
        var retained = h.Db.EntityStates.Single();
        Assert.Equal(2, retained.Version);
        Assert.Equal(newPhoto, JsonSerializer.Deserialize<GarmentSnapshot>(retained.PayloadJson)!.Photos.Single());
        var explicitPhotoUpdate=metadata with {OperationId=Guid.NewGuid(),PayloadJson=JsonSerializer.Serialize(original with {Photos=[oldPhoto with {RelativePath="W001/intentional.jpg"}]})};
        Assert.Equal(SyncApplyStatus.Applied,(await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([explicitPhotoUpdate]),default)).Single().Status);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task UpsertDoesNotReviveRemoteDeletionWithoutExplicitRestore(long baseVersion)
    {
        await using var h=await Fakes.GarmentSyncHarness.CreateAsync(new DateTimeOffset(2026,10,5,10,0,0,TimeSpan.Zero));
        var first=SyncFixtures.GarmentOperation(h.DeviceId,Guid.NewGuid(),changedAt:h.Clock.UtcNow);
        await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([first]),default);
        var delete=first with {OperationId=Guid.NewGuid(),BaseVersion=1,Kind=SyncOperationKind.Delete,ClientChangedAtUtc=h.Clock.UtcNow.AddMinutes(1)};
        await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([delete]),default);
        var edit=first with {OperationId=Guid.NewGuid(),BaseVersion=baseVersion,ClientChangedAtUtc=h.Clock.UtcNow.AddMinutes(2)};
        Assert.Equal("conflict_lost",(await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([edit]),default)).Single().Detail);
        Assert.True(h.Db.EntityStates.Single().IsDeleted);
        Assert.Equal(SyncApplyStatus.Applied,(await h.Service.PushAsync(h.OwnerId,h.DeviceId,new([edit with {OperationId=Guid.NewGuid(),BaseVersion=2,Kind=SyncOperationKind.Restore}]),default)).Single().Status);
    }

    [Fact]
    public async Task MissingAcceptedBaselineDoesNotAllowStalePhotosToReplaceCurrent()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(new DateTimeOffset(2026,10,5,10,0,0,TimeSpan.Zero));
        var sha = new string('a', 64);
        h.Blobs.Add(h.OwnerId, sha, new byte[12]);
        var oldPhoto = SyncFixtures.FrontPhoto(sha);
        var updatedPhoto = oldPhoto with { RelativePath = "W001/updated.jpg" };
        var first = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), photos: [oldPhoto], changedAt: h.Clock.UtcNow);
        var original = JsonSerializer.Deserialize<GarmentSnapshot>(first.PayloadJson)!;
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([first]), default);
        var remote = first with
        {
            OperationId = Guid.NewGuid(), BaseVersion = 1, ClientChangedAtUtc = h.Clock.UtcNow.AddMinutes(1),
            PayloadJson = JsonSerializer.Serialize(original with { Photos = [updatedPhoto] })
        };
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([remote]), default);
        h.Db.SyncRevisions.Remove(h.Db.SyncRevisions.Single(revision => revision.EntityVersion == 1));
        await h.Db.SaveChangesAsync();
        var stale = first with { OperationId = Guid.NewGuid(), BaseVersion = 1, ClientChangedAtUtc = h.Clock.UtcNow.AddMinutes(2) };
        var receipt = (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([stale]), default)).Single();
        Assert.Equal(SyncApplyStatus.Rejected, receipt.Status);
        Assert.Equal("conflict_lost", receipt.Detail);
        Assert.Equal(updatedPhoto, JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson)!.Photos.Single());
    }

    [Fact]
    public async Task InitialImportCanIntentionallyReplacePhotosWithoutAcceptedBaseline()
    {
        await using var h = await Fakes.GarmentSyncHarness.CreateAsync(new DateTimeOffset(2026,10,5,10,0,0,TimeSpan.Zero));
        var sha = new string('a', 64);
        h.Blobs.Add(h.OwnerId, sha, new byte[12]);
        var photo = SyncFixtures.FrontPhoto(sha);
        var first = SyncFixtures.GarmentOperation(h.DeviceId, Guid.NewGuid(), photos: [photo], changedAt: h.Clock.UtcNow);
        await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([first]), default);
        var updatedPhoto = photo with { RelativePath = "W001/imported.jpg" };
        var payload = JsonSerializer.Deserialize<GarmentSnapshot>(first.PayloadJson)! with { Photos = [updatedPhoto] };
        var import = first with { OperationId = Guid.NewGuid(), ClientChangedAtUtc = h.Clock.UtcNow.AddMinutes(1), PayloadJson = JsonSerializer.Serialize(payload) };
        Assert.Equal(SyncApplyStatus.Applied, (await h.Service.PushAsync(h.OwnerId, h.DeviceId, new([import]), default)).Single().Status);
        Assert.Equal(updatedPhoto, JsonSerializer.Deserialize<GarmentSnapshot>(h.Db.EntityStates.Single().PayloadJson)!.Photos.Single());
    }
    [Fact]
    public async Task InvalidMetadataReturnsRejectedReceipt()
    {
        await using var harness = await Fakes.GarmentSyncHarness.CreateAsync(new DateTimeOffset(2026,10,5,10,0,0,TimeSpan.Zero));
        var valid = SyncFixtures.GarmentOperation(harness.DeviceId);
        var item = JsonSerializer.Deserialize<GarmentSnapshot>(valid.PayloadJson)!;
        foreach (var invalid in new[] { item with { Price = -1 }, item with { Condition = (Condition)999 } })
        {
            var operation = valid with { OperationId = Guid.NewGuid(), PayloadJson = JsonSerializer.Serialize(invalid) };
            var receipts = await harness.Service.PushAsync(harness.OwnerId,harness.DeviceId,new([operation]),default);
            Assert.Equal(SyncApplyStatus.Rejected,receipts.Single().Status); Assert.Equal("invalid_payload",receipts.Single().Detail);
        }
    }
    [Fact]
    public void InvalidEnumsAndNegativePriceAreRejected()
    {
        var item = JsonSerializer.Deserialize<GarmentSnapshot>(SyncFixtures.GarmentOperation(Guid.NewGuid()).PayloadJson)!;
        Assert.Throws<ArgumentException>(() => GarmentSyncValidation.ValidateGarment(item with { Price = -1 }, 2026));
        Assert.Throws<ArgumentException>(() => GarmentSyncValidation.ValidateGarment(item with { PrimaryColor = (ColorFamily)999 }, 2026));
        Assert.Throws<ArgumentException>(() => GarmentSyncValidation.ValidateGarment(item with { Condition = (Condition)999 }, 2026));
        Assert.Throws<ArgumentException>(() => GarmentSyncValidation.ValidateGarment(item with { Category = " " }, 2026));
    }
    [Fact]
    public void ToneTextSurvivesDesktopRoundTrip()
    {
        var item = JsonSerializer.Deserialize<GarmentSnapshot>(SyncFixtures.GarmentOperation(Guid.NewGuid()).PayloadJson)! with
        { Colors = "Azul cielo, Blanco", PrimaryColor = ColorFamily.LightBlue, SecondaryColors = "Blanco" };
        var model = Wardrobe.Persistence.Sync.CatalogSnapshotMapper.ToClothingItem(item);
        var root = Directory.CreateTempSubdirectory("wardrobe-tone-roundtrip-").FullName;
        try
        {
            var path = Path.Combine(root, "wardrobe.db"); var store = new Wardrobe.Persistence.WardrobeStore(path); store.Initialize(); store.Save(model);
            var reopened = new Wardrobe.Persistence.WardrobeStore(path); reopened.Initialize();
            var restored = Wardrobe.Persistence.Sync.CatalogSnapshotMapper.ToGarment(reopened.GetById(item.Id)!, false, null, 0);
            Assert.Equal("Azul cielo, Blanco", restored.Colors); Assert.Equal("Blanco", restored.SecondaryColors); Assert.Equal(ColorFamily.LightBlue, restored.PrimaryColor);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(root, recursive: true); }
    }
}
