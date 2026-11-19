using System.Net;
using System.Security.Cryptography;
using System.Text;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.AspNetCore.WebUtilities;
using Wardrobe.Api.Storage;

namespace Wardrobe.Api.Application;

public sealed class TodayPushSettings
{
    public string? PublicKey { get; }
    public string? PrivateKey { get; }
    public string? Subject { get; }
    public bool IsConfigured { get; }
    private readonly string? _dispatchSecret;

    public TodayPushSettings(IConfiguration configuration)
    {
        PublicKey = configuration["TodayPush:PublicKey"];
        PrivateKey = configuration["TodayPush:PrivateKey"];
        Subject = configuration["TodayPush:Subject"];
        _dispatchSecret = configuration["TodayPush:DispatchSecret"];
        IsConfigured = _dispatchSecret is { Length: >= 32 and <= 256 } &&
            TodayPushAddress.IsKey(PublicKey, 65) && TodayPushAddress.IsKey(PrivateKey, 32) &&
            Subject is { Length: > 0 and <= 200 } && (Subject.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ||
                Subject.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
    }

    public bool AuthorizesDispatch(string? header)
    {
        return _dispatchSecret is { } secret && header is { Length: >= 32 and <= 256 } && IsConfigured &&
            CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(header));
    }
}

internal static class TodayPushAddress
{
    public static bool IsAllowed(string? endpoint)
    {
        if (endpoint is not { Length: > 0 and <= 2048 } ||
            endpoint.Any(character => !char.IsAscii(character) || char.IsControl(character) || char.IsWhiteSpace(character)) ||
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            uri.Fragment.Length != 0 || uri.PathAndQuery == "/")
            return false;

        var host = uri.IdnHost;
        return host is "fcm.googleapis.com" or "updates.push.services.mozilla.com" or "push.services.mozilla.com" ||
            host.EndsWith(".push.apple.com", StringComparison.Ordinal) ||
            host.EndsWith(".notify.windows.com", StringComparison.Ordinal);
    }

    public static bool IsKey(string? key, int byteLength)
    {
        if (key is null || key.Length != (byteLength * 8 + 5) / 6 ||
            key.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_'))) return false;
        try
        {
            var bytes = WebEncoders.Base64UrlDecode(key);
            if (bytes.Length != byteLength) return false;
            if (byteLength != 65) return true;
            if (bytes[0] != 4) return false;
            using var point = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new() { X = bytes[1..33], Y = bytes[33..65] }
            });
            return true;
        }
        catch (Exception error) when (error is FormatException or CryptographicException or ArgumentException) { return false; }
    }

    public static string Id(string endpoint) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));
}

public enum TodayPushDelivery { Accepted, Expired, Unavailable }

public interface ITodayPushSender
{
    Task<TodayPushDelivery> SendAsync(TodayPushReminderEntity reminder, bool test, CancellationToken ct);
}

public sealed class WebPushTodaySender(TodayPushSettings settings) : ITodayPushSender, IDisposable
{
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(8) };

    public async Task<TodayPushDelivery> SendAsync(TodayPushReminderEntity reminder, bool test, CancellationToken ct)
    {
        if (!TodayPushAddress.IsAllowed(reminder.Endpoint)) return TodayPushDelivery.Expired;
        if (!settings.IsConfigured) return TodayPushDelivery.Unavailable;
        var client = new PushServiceClient(_http) { AutoRetryAfter = false };
        var subscription = new PushSubscription
        {
            Endpoint = reminder.Endpoint,
            Keys = new Dictionary<string, string> { ["p256dh"] = reminder.P256dh, ["auth"] = reminder.Auth }
        };
        var message = new PushMessage(test ? """{"kind":"test"}""" : """{"kind":"today"}""")
        {
            TimeToLive = test ? 120 : 900,
            Topic = test ? "wardrobe-test" : "wardrobe-today"
        };
        try
        {
            using var authentication = new VapidAuthentication(settings.PublicKey, settings.PrivateKey) { Subject = settings.Subject };
            await client.RequestPushMessageDeliveryAsync(subscription, message, authentication, ct);
            return TodayPushDelivery.Accepted;
        }
        catch (PushServiceClientException error) when (error.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        { return TodayPushDelivery.Expired; }
        catch (Exception error) when (error is PushServiceClientException or HttpRequestException or CryptographicException or ArgumentException ||
            error is OperationCanceledException && !ct.IsCancellationRequested)
        { return TodayPushDelivery.Unavailable; }
    }

    public void Dispose() => _http.Dispose();
}
