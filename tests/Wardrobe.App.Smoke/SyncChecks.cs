using System.IO;
using System.Net.Http;
using System.Windows.Controls;
using Wardrobe.App;

internal static partial class Program
{
    private static void SyncChecks(MainWindow main, string sandbox)
    {
        var connect = (Button)main.FindName("ConnectSyncButton");
        var stateText = (TextBlock)main.FindName("SyncStatusText");
        Require(connect.IsEnabled && stateText.Text.Contains("Sin configurar"), "Sync panel starts honestly without a configured account");
        Require(DesktopApiSettings.PairingPage(DesktopApiSettings.ResolveBaseAddress(null)).AbsoluteUri ==
            "https://mi-ropero.vercel.app/desktop-pair", "Desktop pairing opens the HTTPS passkey flow on the published private app");
        var rejectedInsecureEndpoint = false;
        try
        {
            _ = DesktopApiSettings.ResolveBaseAddress("http://untrusted.example/");
        }
        catch (InvalidOperationException) { rejectedInsecureEndpoint = true; }
        Require(rejectedInsecureEndpoint, "Desktop pairing refuses a non-HTTPS remote endpoint");

        ((ISyncSetupController)main).SimulateCancelledPairingForTest();
        Require(!File.Exists(Path.Combine(sandbox, "desktop-token.bin")), "Cancelled pairing persists no desktop token");

        stateText.Text = "No se pudo sincronizar. Tus cambios locales siguen guardados para reintentarlo.";
        Require(((Button)main.FindName("SideNavArmarioButton")).IsEnabled &&
            ((Button)main.FindName("DashboardButton")).IsEnabled,
            "A recoverable sync failure remains visible without blocking Armario or Outfits");

        using var listener = new LoopbackPairingListener();
        var state = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var callbackUri = listener.CreateLoopbackUri(state);
        var callbackTask = listener.WaitForCompletionAsync(CancellationToken.None);
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, callbackUri)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["deviceId"] = "22222222-2222-2222-2222-222222222222",
                ["deviceToken"] = "single-use-device-authorization",
                ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(10).ToString("O"),
                ["state"] = state
            })
        };
        request.Headers.TryAddWithoutValidation("Origin", "https://mi-ropero.vercel.app");
        var responseTask = http.SendAsync(request);
        var callback = callbackTask.GetAwaiter().GetResult();
        using var response = responseTask.GetAwaiter().GetResult();
        var hasRestrictivePolicy = response.Headers.TryGetValues("Content-Security-Policy", out var policies) &&
            policies.Any(policy => policy.Contains("default-src 'none'", StringComparison.Ordinal));
        var blocksReferrer = response.Headers.TryGetValues("Referrer-Policy", out var referrers) &&
            referrers.Any(policy => policy.Equals("no-referrer", StringComparison.OrdinalIgnoreCase));
        Require(response.IsSuccessStatusCode && callback.DeviceToken == "single-use-device-authorization" && callback.State == state &&
            hasRestrictivePolicy && blocksReferrer,
            "Loopback accepts one-time device authorization in a form body without putting it in the URL");

        using var rejectedListener = new LoopbackPairingListener();
        var expectedState = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));
        var rejectedUri = rejectedListener.CreateLoopbackUri(expectedState);
        var rejectedTask = rejectedListener.WaitForCompletionAsync(CancellationToken.None);
        using var rejectedRequest = new HttpRequestMessage(HttpMethod.Post, rejectedUri)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["deviceId"] = "22222222-2222-2222-2222-222222222222",
                ["deviceToken"] = "must-not-be-accepted",
                ["expiresAtUtc"] = DateTimeOffset.UtcNow.AddMinutes(10).ToString("O"),
                ["state"] = "0000000000000000000000000000000000000000000000000000000000000000"
            })
        };
        rejectedRequest.Headers.TryAddWithoutValidation("Origin", "https://mi-ropero.vercel.app");
        using var rejectedResponse = http.SendAsync(rejectedRequest).GetAwaiter().GetResult();
        try
        {
            _ = rejectedTask.GetAwaiter().GetResult();
            throw new InvalidOperationException("A mismatched pairing state was accepted.");
        }
        catch (UnauthorizedAccessException) { }
        Require(rejectedResponse.StatusCode == System.Net.HttpStatusCode.BadRequest,
            "Loopback rejects a callback from a different pairing state");
    }
}
