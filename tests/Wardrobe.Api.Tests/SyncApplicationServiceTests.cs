using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed partial class SyncApplicationServiceTests
{
    [Fact]
    public async Task SequentialOutfitEditsWithKnownVersionReachLatestSelection()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var initial = new OutfitSnapshot("O001", "Original", ["W001", "W002", "W003"], false, 0);
        var first = new SyncOperation(Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"), harness.DeviceId,
            SyncEntityKind.Outfit, initial.Id, SyncOperationKind.Upsert, 0, harness.Clock.UtcNow, System.Text.Json.JsonSerializer.Serialize(initial));
        var second = first with
        {
            OperationId = Guid.Parse("00000000-0000-0000-0000-000000000001"),
            ClientChangedAtUtc = first.ClientChangedAtUtc.AddMilliseconds(1),
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(initial with { Name = "Última", ItemIds = ["W004", "W002", "W003"] })
        };
        var receipts = await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([first, second]), CancellationToken.None);
        Assert.All(receipts, receipt => Assert.Equal(SyncApplyStatus.Applied, receipt.Status));
        Assert.Single(harness.Db.EntityStates.Where(state => state.EntityKind == SyncEntityKind.Outfit));
        var pull = await harness.Service.PullAsync(harness.OwnerId, 0, CancellationToken.None);
        var snapshot = System.Text.Json.JsonSerializer.Deserialize<OutfitSnapshot>(pull.Changes.Last().PayloadJson)!;
        Assert.Equal("Última", snapshot.Name);
        Assert.Equal(["W004", "W002", "W003"], snapshot.ItemIds);
    }

    [Fact]
    public async Task RepeatedOperationReturnsOriginalRevisionWithoutSecondHistoryEntry()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var operation = SyncFixtures.GarmentOperation(harness.DeviceId);

        var first = await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([operation]), CancellationToken.None);
        var second = await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([operation]), CancellationToken.None);

        Assert.Equal(SyncApplyStatus.Applied, first.Single().Status);
        Assert.Equal(first.Single().ServerRevision, second.Single().ServerRevision);
        Assert.Single(harness.Db.SyncOperations);
        Assert.Empty(harness.Db.EntityHistory);
    }

    [Fact]
    public async Task ReplacementDeviceCanRecoverLostReceiptWithoutApplyingOperationTwice()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var operation = SyncFixtures.GarmentOperation(harness.DeviceId);
        var original = Assert.Single(await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([operation]), CancellationToken.None));
        var replacementId = Guid.NewGuid();
        harness.Db.Devices.Single(d => d.Id == harness.DeviceId).RevokedAtUtc = harness.Clock.UtcNow;
        harness.Db.Devices.Add(new DeviceEntity { Id = replacementId, OwnerId = harness.OwnerId, Name = "PC reemplazado", CreatedAtUtc = harness.Clock.UtcNow });
        await harness.Db.SaveChangesAsync();
        var replay = operation with { DeviceId = replacementId };
        var recovered = Assert.Single(await harness.Service.PushAsync(harness.OwnerId, replacementId, new SyncPushRequest([replay]), CancellationToken.None));
        Assert.Equal(original.ServerRevision, recovered.ServerRevision);
        Assert.Equal(SyncApplyStatus.Applied, recovered.Status);
        Assert.Single(harness.Db.SyncRevisions);
        Assert.Single(harness.Db.SyncOperations);
        Assert.Empty(harness.Db.EntityHistory);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => harness.Service.PushAsync(harness.OwnerId, replacementId, new SyncPushRequest([operation]), CancellationToken.None));

        var otherOwner = Guid.NewGuid();
        var otherDevice = Guid.NewGuid();
        harness.Db.Owners.Add(new OwnerEntity { Id = otherOwner, SingletonKey = 2, CreatedAtUtc = harness.Clock.UtcNow });
        harness.Db.Devices.Add(new DeviceEntity { Id = otherDevice, OwnerId = otherOwner, Name = "Otro propietario", CreatedAtUtc = harness.Clock.UtcNow });
        await harness.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => harness.Service.PushAsync(otherOwner, otherDevice, new SyncPushRequest([operation with { DeviceId = otherDevice }]), CancellationToken.None));
    }

    [Fact]
    public async Task BatchOfNewOperationsAllocatesDistinctIncreasingRevisions()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var first = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            garmentId: "W001");
        var second = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            garmentId: "W002");

        var receipts = await harness.Service.PushAsync(
            harness.OwnerId,
            harness.DeviceId,
            new SyncPushRequest([first, second]),
            CancellationToken.None);

        Assert.Equal([1L, 2L], receipts.Select(receipt => receipt.ServerRevision));
        Assert.Equal(2, harness.Db.SyncRevisions.Count());
    }

    [Fact]
    public async Task OrderedBatchCanApplyTwoSuccessiveEditsToTheSameGarment()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var first = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            changedAt: harness.Clock.UtcNow,
            brand: "Inicial");
        var second = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            baseVersion: 0,
            changedAt: harness.Clock.UtcNow.AddMinutes(1),
            brand: "Actualizada");

        var receipts = await harness.Service.PushAsync(
            harness.OwnerId,
            harness.DeviceId,
            new SyncPushRequest([first, second]),
            CancellationToken.None);

        Assert.Equal([1L, 2L], receipts.Select(receipt => receipt.ServerRevision));
        Assert.Contains("Actualizada", Assert.Single(harness.Db.EntityStates).PayloadJson, StringComparison.Ordinal);
        Assert.Contains("Inicial", Assert.Single(harness.Db.EntityHistory).PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LaterConflictingEditReplacesStateAndPreservesPriorSnapshot()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var initial = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            changedAt: harness.Clock.UtcNow,
            brand: "Inicial");
        var later = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            baseVersion: 0,
            changedAt: harness.Clock.UtcNow.AddMinutes(1),
            brand: "Reciente");

        await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([initial]), CancellationToken.None);
        var result = await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([later]), CancellationToken.None);

        Assert.Equal(SyncApplyStatus.Applied, result.Single().Status);
        Assert.Contains("Reciente", Assert.Single(harness.Db.EntityStates).PayloadJson, StringComparison.Ordinal);
        Assert.Contains("Inicial", Assert.Single(harness.Db.EntityHistory).PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EqualTimestampsUseOrdinalOperationIdToResolveConflict()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var first = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            Guid.Parse("11111111-1111-1111-1111-111111111111"),
            changedAt: harness.Clock.UtcNow,
            brand: "Primera");
        var tieBreaker = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            Guid.Parse("22222222-2222-2222-2222-222222222222"),
            baseVersion: 0,
            changedAt: harness.Clock.UtcNow,
            brand: "Segunda");

        await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([first]), CancellationToken.None);
        await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([tieBreaker]), CancellationToken.None);

        Assert.Contains("Segunda", Assert.Single(harness.Db.EntityStates).PayloadJson, StringComparison.Ordinal);
        Assert.Contains("Primera", Assert.Single(harness.Db.EntityHistory).PayloadJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingReferencedPhotoRejectsOnlyThatOperation()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var operation = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            photos: [SyncFixtures.FrontPhoto(new string('a', 64))]);

        var result = await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([operation]), CancellationToken.None);

        Assert.Equal(SyncApplyStatus.Rejected, result.Single().Status);
        Assert.Equal("media_not_found", result.Single().Detail);
        Assert.Empty(harness.Db.EntityStates);
    }

    [Fact]
    public async Task MissingOriginalBlobRejectsGarmentEvenWhenStudioBlobExists()
    {
        await using var harness = await SyncHarness.CreateAsync();
        var studioSha256 = new string('a', 64);
        var originalSha256 = new string('b', 64);
        harness.Blobs.Add(harness.OwnerId, studioSha256);
        var operation = SyncFixtures.GarmentOperation(
            harness.DeviceId,
            photos: [SyncFixtures.FrontPhoto(studioSha256) with
            {
                SourceSha256 = originalSha256,
                SourceBytes = 42,
                SourceContentType = "image/jpeg"
            }]);

        var result = await harness.Service.PushAsync(harness.OwnerId, harness.DeviceId, new SyncPushRequest([operation]), CancellationToken.None);

        Assert.Equal(SyncApplyStatus.Rejected, result.Single().Status);
        Assert.Equal("media_not_found", result.Single().Detail);
    }

    private sealed class SyncHarness : IAsyncDisposable
    {
        private readonly ApiDbFixture _fixture;

        private SyncHarness(ApiDbFixture fixture, MutableClock clock, InMemoryBlobStore blobs, Guid ownerId, Guid deviceId)
        {
            _fixture = fixture;
            Clock = clock;
            Blobs = blobs;
            OwnerId = ownerId;
            DeviceId = deviceId;
            Service = new SyncApplicationService(fixture.Db, clock, blobs);
        }

        public WardrobeDbContext Db => _fixture.Db;
        public MutableClock Clock { get; }
        public InMemoryBlobStore Blobs { get; }
        public Guid OwnerId { get; }
        public Guid DeviceId { get; }
        public SyncApplicationService Service { get; }

        public static async Task<SyncHarness> CreateAsync()
        {
            var fixture = await ApiDbFixture.CreateAsync();
            var ownerId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
            var deviceId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
            fixture.Db.Owners.Add(new OwnerEntity { Id = ownerId, CreatedAtUtc = DateTimeOffset.UnixEpoch });
            fixture.Db.Devices.Add(new DeviceEntity { Id = deviceId, OwnerId = ownerId, Name = "Prueba", CreatedAtUtc = DateTimeOffset.UnixEpoch });
            await fixture.Db.SaveChangesAsync();
            return new SyncHarness(fixture, new MutableClock(new DateTimeOffset(2026, 9, 21, 10, 0, 0, TimeSpan.Zero)), new InMemoryBlobStore(), ownerId, deviceId);
        }

        public ValueTask DisposeAsync() => _fixture.DisposeAsync();
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }

    private sealed class InMemoryBlobStore : IBlobStore
    {
        private readonly HashSet<string> _hashes = new(StringComparer.Ordinal);

        public Task<bool> ExistsAsync(Guid ownerId, string sha256, CancellationToken cancellationToken) =>
            Task.FromResult(_hashes.Contains($"{ownerId:N}/{sha256}"));

        public async Task PutIfAbsentAsync(Guid ownerId, string sha256, string contentType, Stream content, CancellationToken cancellationToken)
        {
            await using var copy = new MemoryStream();
            await content.CopyToAsync(copy, cancellationToken);
            _hashes.Add($"{ownerId:N}/{sha256}");
        }

        public Task<Stream?> OpenReadAsync(Guid ownerId, string sha256, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(null);

        public void Add(Guid ownerId, string sha256) => _hashes.Add($"{ownerId:N}/{sha256}");
    }
}
