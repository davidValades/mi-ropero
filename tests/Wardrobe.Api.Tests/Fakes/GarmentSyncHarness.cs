using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Tests.Fakes;

internal sealed class GarmentSyncHarness : IAsyncDisposable
{
    private readonly ApiDbFixture _fixture;
    private GarmentSyncHarness(ApiDbFixture fixture, DateTimeOffset utcNow)
    {
        _fixture = fixture; Clock = new(utcNow); Service = new(fixture.Db, Clock, Blobs);
    }
    public WardrobeDbContext Db => _fixture.Db;
    public MutableClock Clock { get; }
    public InMemoryBlobStore Blobs { get; } = new();
    public Guid OwnerId { get; } = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    public Guid DeviceId { get; } = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    public SyncApplicationService Service { get; }
    public static async Task<GarmentSyncHarness> CreateAsync(DateTimeOffset utcNow)
    {
        var harness = new GarmentSyncHarness(await ApiDbFixture.CreateAsync(), utcNow);
        harness.Db.Owners.Add(new OwnerEntity { Id = harness.OwnerId, CreatedAtUtc = utcNow });
        harness.Db.Devices.Add(new DeviceEntity { Id = harness.DeviceId, OwnerId = harness.OwnerId, Name = "Prueba", CreatedAtUtc = utcNow });
        await harness.Db.SaveChangesAsync(); return harness;
    }
    public ValueTask DisposeAsync() => _fixture.DisposeAsync();
}
