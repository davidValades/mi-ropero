using Wardrobe.Api.Identity;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class IdentityApplicationServiceTests
{
    [Fact]
    public async Task BootstrapCreatesExactlyOneOwnerAndReturnsRecoveryCodeOnlyAtCreation()
    {
        await using var harness = await IdentityHarness.CreateAsync();

        var first = await harness.Identity.CompleteBootstrapAsync(
            harness.BootstrapToken,
            harness.Passkeys.ValidRegistration(harness.OwnerId),
            "Mi iPhone",
            CancellationToken.None);

        Assert.Equal(harness.OwnerId, first.OwnerId);
        Assert.NotEmpty(first.RecoveryCode);
        Assert.Single(harness.Db.Owners);
        Assert.DoesNotContain(first.RecoveryCode, Assert.Single(harness.Db.RecoveryCodes).CodeHash, StringComparison.Ordinal);

        await Assert.ThrowsAsync<InvalidOperationException>(() => harness.Identity.CompleteBootstrapAsync(
            harness.BootstrapToken,
            harness.Passkeys.ValidRegistration(harness.OwnerId, "credential-2"),
            "Otro dispositivo",
            CancellationToken.None));
    }

    [Fact]
    public async Task PairingExpiresAtTenMinutesAndCannotBeRedeemedTwice()
    {
        await using var harness = await IdentityHarness.CreateAsync();
        var owner = await harness.BootstrapAsync();
        var expired = await harness.Identity.CreatePairingAsync(owner.DeviceId, "iPhone", CancellationToken.None);
        harness.Clock.Advance(TimeSpan.FromMinutes(10));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => harness.Identity.BeginPairingAsync(expired.Token, CancellationToken.None));

        var active = await harness.Identity.CreatePairingAsync(owner.DeviceId, "iPad", CancellationToken.None);
        var paired = await harness.Identity.CompletePairingAsync(
            active.Token,
            harness.Passkeys.ValidRegistration(harness.OwnerId, "credential-ipad"),
            "Mi iPad",
            CancellationToken.None);

        Assert.NotEqual(owner.DeviceId, paired.DeviceId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => harness.Identity.CompletePairingAsync(
            active.Token,
            harness.Passkeys.ValidRegistration(harness.OwnerId, "credential-reused"),
            "Reintento",
            CancellationToken.None));
    }

    [Fact]
    public async Task RecoveryConsumesOldCodeAndRotatesToANewOne()
    {
        await using var harness = await IdentityHarness.CreateAsync();
        var owner = await harness.BootstrapAsync();

        var recovered = await harness.Identity.CompleteRecoveryAsync(
            harness.OwnerId,
            owner.RecoveryCode,
            harness.Passkeys.ValidRegistration(harness.OwnerId, "credential-recovery"),
            "Nuevo iPhone",
            CancellationToken.None);

        Assert.NotEqual(owner.RecoveryCode, recovered.RecoveryCode);
        Assert.Equal(2, harness.Db.RecoveryCodes.Count());
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => harness.Identity.BeginRecoveryAsync(owner.RecoveryCode, CancellationToken.None));
    }

    [Fact]
    public async Task RecoveryBeginReturnsTheOwnerIdOnlyAfterTheRecoveryCodeIsValidated()
    {
        await using var harness = await IdentityHarness.CreateAsync();
        var owner = await harness.BootstrapAsync();

        var recovery = await harness.Identity.BeginRecoveryAsync(owner.RecoveryCode, CancellationToken.None);

        Assert.Equal(harness.OwnerId, recovery.OwnerId);
        Assert.False(string.IsNullOrWhiteSpace(recovery.Ceremony.CeremonyId));
    }

    [Fact]
    public async Task RevokedDeviceCannotCreateAnotherPairing()
    {
        await using var harness = await IdentityHarness.CreateAsync();
        var owner = await harness.BootstrapAsync();
        var pairing = await harness.Identity.CreatePairingAsync(owner.DeviceId, "iPad", CancellationToken.None);
        var secondary = await harness.Identity.CompletePairingAsync(
            pairing.Token,
            harness.Passkeys.ValidRegistration(harness.OwnerId, "credential-ipad"),
            "Mi iPad",
            CancellationToken.None);

        Assert.True(await harness.Identity.RevokeDeviceAsync(harness.OwnerId, secondary.DeviceId, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => harness.Identity.CreatePairingAsync(secondary.DeviceId, "Otro iPhone", CancellationToken.None));
    }

    [Fact]
    public async Task PendingPairingBecomesInvalidWhenItsCreatorIsRevoked()
    {
        await using var harness = await IdentityHarness.CreateAsync();
        var owner = await harness.BootstrapAsync();
        var pairing = await harness.Identity.CreatePairingAsync(owner.DeviceId, "iPad", CancellationToken.None);

        Assert.True(await harness.Identity.RevokeDeviceAsync(harness.OwnerId, owner.DeviceId, CancellationToken.None));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => harness.Identity.BeginPairingAsync(pairing.Token, CancellationToken.None));
    }

    [Fact]
    public async Task CodePairingCreatesDeviceWithoutCreatingAnotherPasskey()
    {
        await using var harness = await IdentityHarness.CreateAsync();
        var owner = await harness.BootstrapAsync();
        var ticket = await harness.Identity.CreatePairingAsync(owner.DeviceId, "PC", CancellationToken.None);
        var paired = await harness.Identity.CompleteCodePairingAsync(ticket.Token, " Mi PC ", CancellationToken.None);
        Assert.Equal(owner.OwnerId, paired.OwnerId);
        Assert.Single(harness.Db.PasskeyCredentials);
        Assert.Equal("Mi PC", harness.Db.Devices.Single(d => d.Id == paired.DeviceId).Name);
        Assert.Equal(paired.DeviceId, harness.Db.Pairings.Single().RedeemedByDeviceId);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => harness.Identity.CompleteCodePairingAsync(ticket.Token, "PC", CancellationToken.None));
        Assert.Equal(2, harness.Db.Devices.Count());
    }

    [Fact]
    public async Task CodePairingRejectsExpiryAtExactlyTenMinutes()
    {
        await using var harness = await IdentityHarness.CreateAsync();
        var owner = await harness.BootstrapAsync();
        var ticket = await harness.Identity.CreatePairingAsync(owner.DeviceId, "PC", CancellationToken.None);
        harness.Clock.Advance(TimeSpan.FromMinutes(10));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => harness.Identity.CompleteCodePairingAsync(ticket.Token, "PC", CancellationToken.None));
        Assert.Single(harness.Db.Devices);
        Assert.Null(harness.Db.Pairings.Single().RedeemedAtUtc);
    }

    private sealed class IdentityHarness : IAsyncDisposable
    {
        private readonly ApiDbFixture _fixture;

        private IdentityHarness(ApiDbFixture fixture, MutableClock clock, FakePasskeyRelyingParty passkeys, IdentityApplicationService identity, string bootstrapToken, Guid ownerId)
        {
            _fixture = fixture;
            Clock = clock;
            Passkeys = passkeys;
            Identity = identity;
            BootstrapToken = bootstrapToken;
            OwnerId = ownerId;
        }

        public WardrobeDbContext Db => _fixture.Db;
        public MutableClock Clock { get; }
        public FakePasskeyRelyingParty Passkeys { get; }
        public IdentityApplicationService Identity { get; }
        public string BootstrapToken { get; }
        public Guid OwnerId { get; }

        public static async Task<IdentityHarness> CreateAsync()
        {
            var fixture = await ApiDbFixture.CreateAsync();
            var clock = new MutableClock(new DateTimeOffset(2026, 9, 21, 10, 0, 0, TimeSpan.Zero));
            var passkeys = new FakePasskeyRelyingParty();
            var tokenGenerator = new SequenceTokenGenerator("recovery-one", "pairing-expired", "pairing-active", "recovery-two");
            var hasher = new RecoveryCodeHasher(iterations: 1_000);
            const string bootstrapToken = "bootstrap-token";
            var identity = new IdentityApplicationService(fixture.Db, passkeys, clock, hasher, tokenGenerator, hasher.Hash(bootstrapToken));
            return new IdentityHarness(fixture, clock, passkeys, identity, bootstrapToken, Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa"));
        }

        public Task<DeviceRegistrationResult> BootstrapAsync() => Identity.CompleteBootstrapAsync(
            BootstrapToken,
            Passkeys.ValidRegistration(OwnerId),
            "Mi iPhone",
            CancellationToken.None);

        public ValueTask DisposeAsync() => _fixture.DisposeAsync();
    }

    private sealed class SequenceTokenGenerator(params string[] values) : ITokenGenerator
    {
        private readonly Queue<string> _values = new(values);

        public string Create() => _values.Dequeue();
    }
}
