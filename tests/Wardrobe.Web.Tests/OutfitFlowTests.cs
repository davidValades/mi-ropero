using Wardrobe.Web.State;
using Wardrobe.Web.Sync;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class OutfitFlowTests
{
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
