using System.Security.Cryptography;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.EntityFrameworkCore;
using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Identity;

/// <summary>
/// Adapta Fido2NetLib al núcleo de identidad. Ninguna respuesta WebAuthn ni reto
/// llega a los controladores de negocio sin haber pasado por la comprobación del protocolo.
/// </summary>
public sealed class Fido2PasskeyRelyingParty(IFido2 fido2, WardrobeDbContext db, IClock clock) : IPasskeyRelyingParty
{
    private static readonly TimeSpan CeremonyLifetime = TimeSpan.FromMinutes(5);

    public async Task<PasskeyCeremony> BeginRegistrationAsync(Guid ownerId, string deviceName, CancellationToken cancellationToken)
    {
        if (ownerId == Guid.Empty || string.IsNullOrWhiteSpace(deviceName))
            throw InvalidPasskey();

        try
        {
            var options = fido2.RequestNewCredential(new RequestNewCredentialParams
            {
                User = new Fido2User
                {
                    Id = ownerId.ToByteArray(),
                    Name = "ropero-" + ownerId.ToString("N"),
                    DisplayName = deviceName
                },
                ExcludeCredentials = [],
                AuthenticatorSelection = new AuthenticatorSelection
                {
                    ResidentKey = ResidentKeyRequirement.Required,
                    UserVerification = UserVerificationRequirement.Required
                },
                AttestationPreference = AttestationConveyancePreference.None,
                Extensions = new AuthenticationExtensionsClientInputs
                {
                    CredProps = true
                }
            });

            return await StoreCeremonyAsync(PasskeyCeremonyKind.Registration, ownerId, options.ToJson(), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            throw InvalidPasskey();
        }
    }

    public async Task<VerifiedPasskey> CompleteRegistrationAsync(PasskeyRegistrationResponse response, CancellationToken cancellationToken)
    {
        try
        {
            var ceremony = await TakeCeremonyAsync(response.CeremonyId, PasskeyCeremonyKind.Registration, cancellationToken);
            if (!ceremony.OwnerId.HasValue)
                throw InvalidPasskey();

            var originalOptions = CredentialCreateOptions.FromJson(ceremony.OptionsJson);
            var attestationResponse = Deserialize<AuthenticatorAttestationRawResponse>(response.ResponseJson);
            var credential = await fido2.MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = attestationResponse,
                OriginalOptions = originalOptions,
                IsCredentialIdUniqueToUserCallback = IsCredentialUniqueAsync
            }, cancellationToken);

            var credentialId = credential.Id?.ToString();
            if (string.IsNullOrWhiteSpace(credentialId))
                throw InvalidPasskey();

            return new VerifiedPasskey(
                credentialId,
                credential.PublicKey,
                credential.SignCount,
                ceremony.OwnerId.Value);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            throw;
        }
        catch
        {
            throw InvalidPasskey();
        }
    }

    public async Task<PasskeyCeremony> BeginAuthenticationAsync(CancellationToken cancellationToken)
    {
        try
        {
            var options = fido2.GetAssertionOptions(new GetAssertionOptionsParams
            {
                AllowedCredentials = [],
                UserVerification = UserVerificationRequirement.Required,
                Extensions = new AuthenticationExtensionsClientInputs
                {
                    CredProps = true
                }
            });

            return await StoreCeremonyAsync(PasskeyCeremonyKind.Authentication, null, options.ToJson(), cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            throw InvalidPasskey();
        }
    }

    public async Task<VerifiedPasskeyAssertion> CompleteAuthenticationAsync(PasskeyAuthenticationResponse response, CancellationToken cancellationToken)
    {
        try
        {
            var ceremony = await TakeCeremonyAsync(response.CeremonyId, PasskeyCeremonyKind.Authentication, cancellationToken);
            var originalOptions = AssertionOptions.FromJson(ceremony.OptionsJson);
            var assertionResponse = Deserialize<AuthenticatorAssertionRawResponse>(response.ResponseJson);
            var credentialId = assertionResponse.RawId.ToString();
            var storedCredential = await db.PasskeyCredentials.SingleOrDefaultAsync(
                candidate => candidate.CredentialId == credentialId,
                cancellationToken);
            if (storedCredential is null)
                throw InvalidPasskey();

            var result = await fido2.MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = assertionResponse,
                OriginalOptions = originalOptions,
                StoredPublicKey = storedCredential.PublicKey,
                StoredSignatureCounter = storedCredential.SignatureCounter,
                IsUserHandleOwnerOfCredentialIdCallback = (arguments, _) => Task.FromResult(
                    string.Equals(arguments.CredentialId.ToString(), storedCredential.CredentialId, StringComparison.Ordinal) &&
                    arguments.UserHandle is not null &&
                    CryptographicOperations.FixedTimeEquals(arguments.UserHandle, storedCredential.OwnerId.ToByteArray()))
            }, cancellationToken);

            var verifiedCredentialId = result.CredentialId?.ToString();
            if (string.IsNullOrWhiteSpace(verifiedCredentialId))
                throw InvalidPasskey();

            return new VerifiedPasskeyAssertion(verifiedCredentialId, result.SignCount, storedCredential.OwnerId);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (UnauthorizedAccessException)
        {
            throw;
        }
        catch
        {
            throw InvalidPasskey();
        }
    }

    private async Task<PasskeyCeremony> StoreCeremonyAsync(
        PasskeyCeremonyKind kind,
        Guid? ownerId,
        string optionsJson,
        CancellationToken cancellationToken)
    {
        var ceremony = new PasskeyCeremonyEntity
        {
            Id = Guid.NewGuid(),
            Kind = kind,
            OwnerId = ownerId,
            OptionsJson = optionsJson,
            ExpiresAtUtc = clock.UtcNow.Add(CeremonyLifetime)
        };
        db.PasskeyCeremonies.Add(ceremony);
        await db.SaveChangesAsync(cancellationToken);
        return new PasskeyCeremony(ceremony.Id.ToString("N"), optionsJson);
    }

    private async Task<PasskeyCeremonyEntity> TakeCeremonyAsync(
        string ceremonyId,
        PasskeyCeremonyKind expectedKind,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(ceremonyId, "N", out var id))
            throw InvalidPasskey();

        var ceremony = await db.PasskeyCeremonies.SingleOrDefaultAsync(
            candidate => candidate.Id == id && candidate.Kind == expectedKind,
            cancellationToken);
        if (ceremony is null || ceremony.ExpiresAtUtc <= clock.UtcNow)
            throw InvalidPasskey();

        // Se borra antes de verificar para que un reto no pueda reutilizarse tras una respuesta errónea.
        db.PasskeyCeremonies.Remove(ceremony);
        await db.SaveChangesAsync(cancellationToken);
        return ceremony;
    }

    private Task<bool> IsCredentialUniqueAsync(IsCredentialIdUniqueToUserParams arguments, CancellationToken cancellationToken) =>
        db.PasskeyCredentials.AllAsync(
            credential => credential.CredentialId != arguments.CredentialId.ToString(),
            cancellationToken);

    private static T Deserialize<T>(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw InvalidPasskey();

        return JsonSerializer.Deserialize<T>(json) ?? throw InvalidPasskey();
    }

    private static UnauthorizedAccessException InvalidPasskey() =>
        new("La validación de passkey no es válida.");
}
