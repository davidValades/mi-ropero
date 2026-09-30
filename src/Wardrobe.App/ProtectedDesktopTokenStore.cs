using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Wardrobe.App;

public sealed record DesktopDeviceCredential(Guid DeviceId, string DeviceToken, DateTimeOffset ExpiresAtUtc);

public sealed class ProtectedDesktopTokenStore
{
    private readonly string _path;

    public ProtectedDesktopTokenStore(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("La ruta de la credencial es obligatoria.", nameof(path));
        _path = Path.GetFullPath(path);
    }

    public bool Exists => File.Exists(_path);

    public void Save(PairingResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.DeviceId == Guid.Empty || string.IsNullOrWhiteSpace(result.DeviceToken))
            throw new ArgumentException("La respuesta de emparejamiento no contiene una credencial válida.", nameof(result));

        var data = JsonSerializer.SerializeToUtf8Bytes(new DesktopDeviceCredential(
            result.DeviceId,
            result.DeviceToken,
            result.ExpiresAtUtc));
        var protectedData = ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
        var directory = Path.GetDirectoryName(_path)!;
        Directory.CreateDirectory(directory);
        var temporary = _path + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, protectedData);
            File.Move(temporary, _path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    public DesktopDeviceCredential? TryRead()
    {
        if (!File.Exists(_path)) return null;
        try
        {
            var protectedData = File.ReadAllBytes(_path);
            var data = ProtectedData.Unprotect(protectedData, null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<DesktopDeviceCredential>(data);
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
