using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Wardrobe.Api.Application;
using Wardrobe.Api.Endpoints;
using Wardrobe.Api.Identity;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class PasswordAccessEndpointTests : IAsyncLifetime, IDisposable
{
    private readonly ApiFactory factory = new();
    private const string TestPassword = "synthetic-password";
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Guid _device = Guid.NewGuid();

    public async Task InitializeAsync()
    {
        await factory.ResetDatabaseAsync();
        await factory.SeedDeviceSessionAsync(_owner, _device, "password-test-existing-session");
    }

    public Task DisposeAsync() => Task.CompletedTask;
    public void Dispose() => factory.Dispose();

    [Fact]
    public async Task DisabledPasswordFailsClosedWithoutRequiringPasskey()
    {
        using var browser = CreateBrowser();
        var response = await SendAsync(browser, TestPassword);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("password_unavailable", (await response.Content.ReadFromJsonAsync<ApiError>())!.Code);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task PasswordSignsIntoExistingWardrobeWithoutPasskey()
    {
        await EnableAsync();
        using var browser = CreateBrowser();
        var response = await SendAsync(browser, TestPassword);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var session = (await response.Content.ReadFromJsonAsync<SessionResponse>())!;
        Assert.Equal(_owner, session.OwnerId);
        Assert.NotEqual(_device, session.DeviceId);
        Assert.Null(session.DeviceToken);
        Assert.Null(session.RecoveryCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/api/sync/pull?after=0")).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
        Assert.Equal(1, await db.Owners.CountAsync());
        Assert.Empty(await db.PasskeyCredentials.ToListAsync());
        Assert.Empty(await db.EntityStates.ToListAsync());
        Assert.Equal(2, await db.Devices.CountAsync());
    }

    [Theory]
    [InlineData("incorrect")]
    [InlineData(" synthetic-password")]
    [InlineData("synthetic-password ")]
    public async Task InvalidPasswordNeverIssuesSession(string password)
    {
        await EnableAsync();
        using var browser = CreateBrowser();
        var response = await SendAsync(browser, password);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("password_incorrect", (await response.Content.ReadFromJsonAsync<ApiError>())!.Code);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/api/sync/pull?after=0")).StatusCode);
        await AssertCountsAsync(devices: 1, sessions: 1, failures: 1);
    }

    [Fact]
    public async Task FiveFailuresPersistAcrossApplicationInstancesAndUnlockAfterFifteenMinutes()
    {
        await EnableAsync();
        var clock = new MutableClock(new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.Zero));
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock))));
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            using var browser = CreateBrowser(host);
            var response = await SendAsync(browser, "wrong");
            Assert.Equal(attempt == 5 ? HttpStatusCode.TooManyRequests : HttpStatusCode.Unauthorized, response.StatusCode);
        }
        using var restartedHost = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IClock>(clock))));
        using var nextScopeBrowser = CreateBrowser(restartedHost);
        clock.Advance(TimeSpan.FromSeconds(899));
        var stillLocked = await SendAsync(nextScopeBrowser, TestPassword);
        Assert.Equal(HttpStatusCode.TooManyRequests, stillLocked.StatusCode);
        Assert.Equal("password_locked", (await stillLocked.Content.ReadFromJsonAsync<ApiError>())!.Code);
        Assert.Equal(TimeSpan.FromSeconds(1), stillLocked.Headers.RetryAfter?.Delta);
        Assert.False(stillLocked.Headers.Contains("Set-Cookie"));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(nextScopeBrowser, TestPassword)).StatusCode);
        await AssertCountsAsync(devices: 2, sessions: 2, failures: 0);
    }

    [Fact]
    public async Task ValidLoginResetsEarlierFailures()
    {
        await EnableAsync();
        using var browser = CreateBrowser();
        for (var index = 0; index < 4; index++) Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(browser, "wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(browser, TestPassword)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(browser, "wrong")).StatusCode);
        await AssertCountsAsync(devices: 2, sessions: 2, failures: 1);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("https://foreign.example")]
    public async Task OriginMustMatchBeforePasswordIsChecked(string? origin)
    {
        await EnableAsync();
        using var browser = CreateBrowser();
        browser.DefaultRequestHeaders.Remove("Origin");
        if (origin is not null) browser.DefaultRequestHeaders.Add("Origin", origin);
        var response = await SendAsync(browser, TestPassword);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        await AssertCountsAsync(devices: 1, sessions: 1, failures: 0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task MissingOrAmbiguousOwnerFailsClosed(int ownerCount)
    {
        await EnableAsync();
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
            if (ownerCount == 0)
            {
                await db.Sessions.ExecuteDeleteAsync();
                await db.Devices.ExecuteDeleteAsync();
                await db.Owners.ExecuteDeleteAsync();
            }
            else db.Owners.Add(new OwnerEntity { Id = Guid.NewGuid(), SingletonKey = 2 });
            await db.SaveChangesAsync();
        }
        using var browser = CreateBrowser();
        var response = await SendAsync(browser, TestPassword);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("active")]
    [InlineData("revoked")]
    [InlineData("foreign")]
    public async Task DeviceReuseNeverReactivatesRevokedOrForeignDevice(string kind)
    {
        await EnableAsync();
        var requestedId = _device;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
            var device = await db.Devices.SingleAsync();
            if (kind == "revoked") device.RevokedAtUtc = DateTimeOffset.UtcNow;
            if (kind == "foreign") { device.OwnerId = Guid.NewGuid(); db.Owners.Add(new OwnerEntity { Id = device.OwnerId, SingletonKey = 2 }); }
            await db.SaveChangesAsync();
        }
        using var browser = CreateBrowser();
        var response = await browser.PostAsJsonAsync("/api/auth/password", new { password = TestPassword, deviceName = "Navegador", existingDeviceId = requestedId });
        if (kind == "foreign")
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.False(response.Headers.Contains("Set-Cookie"));
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var session = (await response.Content.ReadFromJsonAsync<SessionResponse>())!;
            if (kind == "active") Assert.Equal(requestedId, session.DeviceId);
            else Assert.NotEqual(requestedId, session.DeviceId);
        }
        await using var check = factory.Services.CreateAsyncScope();
        var stored = await check.ServiceProvider.GetRequiredService<WardrobeDbContext>().Devices.SingleAsync(device => device.Id == requestedId);
        if (kind == "revoked") Assert.NotNull(stored.RevokedAtUtc);
    }

    [Fact]
    public async Task FailedSessionIssuanceRollsBackSuccessfulLogin()
    {
        await EnableAsync();
        using var failingHost = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Scoped<IDeviceSessionIssuer, FailingIssuer>())));
        using var browser = CreateBrowser(failingHost);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(browser, "wrong")).StatusCode);
        var response = await SendAsync(browser, TestPassword);
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        await AssertCountsAsync(devices: 1, sessions: 1, failures: 1);
    }

    [Fact]
    public async Task SerializationRetryDoesNotCreateDuplicateDevices()
    {
        await EnableAsync();
        using var host = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Scoped<IDeviceSessionIssuer, RetryingIssuer>())));
        using var browser = CreateBrowser(host);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(browser, TestPassword)).StatusCode);
        await AssertCountsAsync(devices: 2, sessions: 2, failures: 0);
    }

    [Fact]
    public async Task RequestLimitDoesNotReplacePersistentFailureLockout()
    {
        await EnableAsync();
        using var browser = CreateBrowser();
        for (var index = 0; index < 20; index++) await SendAsync(browser, "wrong");
        var response = await SendAsync(browser, TestPassword);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("password_rate_limited", (await response.Content.ReadFromJsonAsync<ApiError>())!.Code);
        await AssertCountsAsync(devices: 1, sessions: 1, failures: 5);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(128, true)]
    [InlineData(129, false)]
    public async Task PasswordLengthBoundariesAreValidatedWithoutDefaultCredential(int length, bool valid)
    {
        var password = new string('p', length);
        await EnableAsync(length == 0 ? TestPassword : password);
        using var browser = CreateBrowser();
        var response = await SendAsync(browser, password);
        Assert.Equal(valid ? HttpStatusCode.OK : HttpStatusCode.BadRequest, response.StatusCode);
        await AssertCountsAsync(devices: valid ? 2 : 1, sessions: valid ? 2 : 1, failures: 0);
    }

    [Theory]
    [InlineData(null, "Navegador")]
    [InlineData("synthetic-password", null)]
    [InlineData("synthetic-password", " ")]
    public async Task MissingCredentialsCannotIssueOrConsumeLoginAttempt(string? password, string? deviceName)
    {
        await EnableAsync();
        using var browser = CreateBrowser();
        var response = await browser.PostAsJsonAsync("/api/auth/password", new { password, deviceName });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        await AssertCountsAsync(devices: 1, sessions: 1, failures: 0);
    }

    [Theory]
    [InlineData(80, true)]
    [InlineData(81, false)]
    public async Task DeviceNameHasBoundedLength(int length, bool valid)
    {
        await EnableAsync();
        using var browser = CreateBrowser();
        var response = await browser.PostAsJsonAsync("/api/auth/password", new { password = TestPassword, deviceName = new string('n', length) });
        Assert.Equal(valid ? HttpStatusCode.OK : HttpStatusCode.BadRequest, response.StatusCode);
        await AssertCountsAsync(devices: valid ? 2 : 1, sessions: valid ? 2 : 1, failures: 0);
    }

    private async Task EnableAsync(string password = TestPassword)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
        var access = await db.PasswordAccess.SingleAsync();
        access.PasswordHash = new RecoveryCodeHasher(1000).Hash(password);
        await db.SaveChangesAsync();
    }

    private async Task AssertCountsAsync(int devices, int sessions, int failures)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
        Assert.Equal(devices, await db.Devices.CountAsync());
        Assert.Equal(sessions, await db.Sessions.CountAsync());
        Assert.Equal(failures, (await db.PasswordAccess.SingleAsync()).FailedAttempts);
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient browser, string password) =>
        browser.PostAsJsonAsync("/api/auth/password", new { password, deviceName = "Navegador" });

    private HttpClient CreateBrowser(WebApplicationFactory<Program>? host = null)
    {
        var browser = (host ?? factory).CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        browser.DefaultRequestHeaders.Add("Origin", "https://localhost");
        return browser;
    }

    private sealed class FailingIssuer : IDeviceSessionIssuer
    {
        public Task<IssuedDeviceSession> CreateAsync(Guid owner, Guid device, CancellationToken ct) =>
            throw new InvalidOperationException("Synthetic session failure.");
    }

    private sealed class RetryingIssuer(DeviceSessionService inner) : IDeviceSessionIssuer
    {
        private bool _failed;
        public Task<IssuedDeviceSession> CreateAsync(Guid owner, Guid device, CancellationToken ct)
        {
            if (!_failed)
            {
                _failed = true;
                throw new PostgresException("Synthetic serialization", "ERROR", "ERROR", PostgresErrorCodes.SerializationFailure);
            }
            return inner.CreateAsync(owner, device, ct);
        }
    }
}
