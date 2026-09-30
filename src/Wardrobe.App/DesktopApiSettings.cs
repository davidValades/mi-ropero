namespace Wardrobe.App;

public static class DesktopApiSettings
{
    public const string ProductionBaseAddress = "https://mi-ropero.vercel.app/";

    public static Uri ResolveBaseAddress(string? configuredAddress)
    {
        var address = string.IsNullOrWhiteSpace(configuredAddress) ? ProductionBaseAddress : configuredAddress.Trim();
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
            throw new InvalidOperationException("WARDROBE_API_BASE_URL debe ser una URL HTTPS válida.");

        return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/", UriKind.Absolute);
    }

    public static Uri PairingPage(Uri baseAddress) => new(baseAddress ?? throw new ArgumentNullException(nameof(baseAddress)), "desktop-pair");
}
