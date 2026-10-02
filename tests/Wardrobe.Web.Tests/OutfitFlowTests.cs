using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Wardrobe.Domain;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitFlowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavingCannotSilentlyDropAnUnavailableJacketBase(bool deleted)
    {
        var store = new FakeLocalWardrobeStore();
        var local = WebFixtures.OutfitReadyWardrobe();
        var garments = new Dictionary<string, Wardrobe.Contracts.GarmentSnapshot>(local.Garments);
        garments["J1"] = garments["W001"] with { Id = "J1", Category = "Chaqueta" };
        await store.SaveSnapshotAsync(local with { Garments = garments }, CancellationToken.None);
        var state = new PwaWardrobeState(store, new WebSyncClient(new FakeWardrobeApiClient(), store));
        await state.LoadAsync(CancellationToken.None);
        await state.SelectBaseAsync("J1", CancellationToken.None);
        garments["J1"] = garments["J1"] with
        {
            Availability = deleted ? Availability.Available : Availability.Laundry,
            IsDeleted = deleted
        };
        await store.SaveSnapshotAsync(local with { Garments = garments }, CancellationToken.None);
        // A catalog refresh must not erase the identity of the fixed anchor.
        await state.LoadAsync(CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => state.SaveOutfitAsync("No sin mi chaqueta", CancellationToken.None));
        Assert.Empty((await store.ReadAsync(CancellationToken.None)).Outbox);
        Assert.Empty((await store.ReadAsync(CancellationToken.None)).Outfits);
    }

    [Fact]
    public async Task BaseGarmentShowsThreeHarmonyGroupsAndQueuesSavedOutfit()
    {
        var store = new FakeLocalWardrobeStore();
        await store.SaveSnapshotAsync(WebFixtures.OutfitReadyWardrobe(), CancellationToken.None);
        var state = new PwaWardrobeState(store, new WebSyncClient(new FakeWardrobeApiClient().AcceptingOperations(), store), new FixedTimeProvider());
        await state.LoadAsync(CancellationToken.None);

        await state.SelectBaseAsync("W001", CancellationToken.None);

        Assert.Equal(["Fácil y equilibrada", "Tonal y análoga", "Contraste medido"], state.Groups.Select(group => group.Name));

        await state.SaveOutfitAsync("Oficina verde", CancellationToken.None);

        var local = await store.ReadAsync(CancellationToken.None);
        Assert.Single(local.Outbox);
        Assert.Single(local.Outfits.Values);
        Assert.Equal("Oficina verde", local.Outfits.Values.Single().Name);
    }

    [Fact]
    public async Task SecurityStateRevokesOnlyTheDeviceTheUserSelected()
    {
        var api = new FakeWardrobeApiClient().WithDevices("Mi iPhone", "Windows");
        var security = new PwaSecurityState(api, new FixedTimeProvider());
        await security.LoadAsync(CancellationToken.None);
        var windows = security.Devices.Single(device => device.Name == "Windows");

        await security.RevokeAsync(windows.DeviceId, CancellationToken.None);

        Assert.Equal(["Windows"], api.RevokedDeviceNames);
    }

    [Fact]
    public async Task SecurityStateCreatesTenMinuteOpaquePairingQr()
    {
        var api = new FakeWardrobeApiClient().WithDevices("Mi iPhone");
        var security = new PwaSecurityState(api, new FixedTimeProvider());

        await security.CreatePairingQrAsync("Nuevo iPhone", CancellationToken.None);

        Assert.NotNull(security.PairingQr);
        Assert.Equal(TimeSpan.FromMinutes(10), security.PairingQr!.ValidFor);
        Assert.DoesNotContain("device-token", security.PairingQr.Token, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FixedTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 9, 21, 10, 0, 0, TimeSpan.Zero);
    }
}
