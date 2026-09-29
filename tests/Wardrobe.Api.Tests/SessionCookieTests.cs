using Microsoft.AspNetCore.Http;
using Wardrobe.Api.Endpoints;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class SessionCookieTests
{
    [Fact]
    public void BrowserSessionCookieIsScopedToTheWholeApiAndCannotBeReadByScripts()
    {
        var context = new DefaultHttpContext();

        SessionCookie.Append(context.Response, new IssuedDeviceSession("opaque-token", DateTimeOffset.UtcNow.AddDays(1)));

        var header = Assert.Single(context.Response.Headers.SetCookie)?.ToLowerInvariant()
            ?? throw new InvalidOperationException("La cookie de sesión no se generó.");
        Assert.Contains("path=/", header, StringComparison.Ordinal);
        Assert.Contains("httponly", header, StringComparison.Ordinal);
        Assert.Contains("secure", header, StringComparison.Ordinal);
        Assert.Contains("samesite=strict", header, StringComparison.Ordinal);
        Assert.DoesNotContain("domain=", header, StringComparison.Ordinal);
    }
}
