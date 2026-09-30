namespace Wardrobe.Api.Identity;

public interface IPasskeyRelyingParty
{
    Task<PasskeyCeremony> BeginRegistrationAsync(Guid ownerId, string deviceName, CancellationToken cancellationToken);

    Task<VerifiedPasskey> CompleteRegistrationAsync(PasskeyRegistrationResponse response, CancellationToken cancellationToken);

    Task<PasskeyCeremony> BeginAuthenticationAsync(CancellationToken cancellationToken);

    Task<VerifiedPasskeyAssertion> CompleteAuthenticationAsync(PasskeyAuthenticationResponse response, CancellationToken cancellationToken);
}

public sealed record PasskeyCeremony(string CeremonyId, string PublicKeyOptionsJson);

public sealed record RecoveryBeginResult(Guid OwnerId, PasskeyCeremony Ceremony);

public sealed record PasskeyRegistrationResponse(string CeremonyId, string ResponseJson);

public sealed record PasskeyAuthenticationResponse(string CeremonyId, string ResponseJson);

public sealed record VerifiedPasskey(string CredentialId, byte[] PublicKey, uint SignatureCounter, Guid OwnerId);

public sealed record VerifiedPasskeyAssertion(string CredentialId, uint SignatureCounter, Guid OwnerId);
