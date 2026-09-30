using Wardrobe.Api.Identity;

namespace Wardrobe.Api.Tests.Fakes;

internal sealed class FakePasskeyRelyingParty : IPasskeyRelyingParty
{
    public PasskeyRegistrationResponse ValidRegistration(Guid ownerId, string credentialId = "credential-1") =>
        new("ceremony-" + ownerId.ToString("N"), ownerId.ToString("N") + ":" + credentialId);

    public Task<PasskeyCeremony> BeginRegistrationAsync(Guid ownerId, string deviceName, CancellationToken cancellationToken) =>
        Task.FromResult(new PasskeyCeremony("ceremony-" + ownerId.ToString("N"), "{\"challenge\":\"test\"}"));

    public Task<VerifiedPasskey> CompleteRegistrationAsync(PasskeyRegistrationResponse response, CancellationToken cancellationToken)
    {
        var parts = response.ResponseJson.Split(':', 2);
        return Task.FromResult(new VerifiedPasskey(parts[1], [1, 2, 3], 0, Guid.ParseExact(parts[0], "N")));
    }

    public Task<PasskeyCeremony> BeginAuthenticationAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new PasskeyCeremony("authentication", "{\"challenge\":\"test\"}"));

    public Task<VerifiedPasskeyAssertion> CompleteAuthenticationAsync(PasskeyAuthenticationResponse response, CancellationToken cancellationToken)
    {
        var parts = response.ResponseJson.Split(':', 2);
        return Task.FromResult(new VerifiedPasskeyAssertion(parts[1], 1, Guid.ParseExact(parts[0], "N")));
    }
}
