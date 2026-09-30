using System.Security.Cryptography;
using System.Text;

namespace Wardrobe.Api.Identity;

public sealed class RecoveryCodeHasher
{
    private const string Version = "v1";
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private readonly int _iterations;

    public RecoveryCodeHasher(int iterations = 600_000)
    {
        if (iterations < 1_000)
            throw new ArgumentOutOfRangeException(nameof(iterations), "El coste de derivación debe ser de al menos 1.000 iteraciones.");

        _iterations = iterations;
    }

    public string Hash(string value)
    {
        var bytes = GetInputBytes(value);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(bytes, salt, _iterations, HashAlgorithmName.SHA256, HashBytes);
        return string.Join('$', Version, _iterations, Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    public bool Verify(string value, string encodedHash)
    {
        if (string.IsNullOrWhiteSpace(value) || string.IsNullOrWhiteSpace(encodedHash))
            return false;

        var parts = encodedHash.Split('$');
        if (parts.Length != 4 || !string.Equals(parts[0], Version, StringComparison.Ordinal) ||
            !int.TryParse(parts[1], out var iterations) || iterations < 1_000)
            return false;

        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            if (salt.Length != SaltBytes || expected.Length != HashBytes)
                return false;

            var actual = Rfc2898DeriveBytes.Pbkdf2(GetInputBytes(value), salt, iterations, HashAlgorithmName.SHA256, HashBytes);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] GetInputBytes(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("El código no puede estar vacío.", nameof(value));

        return Encoding.UTF8.GetBytes(value);
    }
}

public interface ITokenGenerator
{
    string Create();
}

public sealed class CryptographicTokenGenerator : ITokenGenerator
{
    public string Create()
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        return token.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
