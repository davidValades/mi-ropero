using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wardrobe.Api.Application;
using Wardrobe.Api.Storage;
using Wardrobe.Api.Tests.Fakes;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Api.Tests;

public sealed class TodayPushReminderTests
{
    [Theory]
    [InlineData("TodayPush:PublicKey")]
    [InlineData("TodayPush:PrivateKey")]
    [InlineData("TodayPush:Subject")]
    [InlineData("TodayPush:DispatchSecret")]
    public async Task ExplicitServerConfigurationTakesPrecedenceOverVault(string key)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [key] = "explicit-server-value" }).Build();

        await TodayPushVaultConfiguration.LoadAsync(services, configuration);

        Assert.Equal("explicit-server-value", configuration[key]);
        Assert.False(new TodayPushSettings(configuration).IsConfigured);
    }

    [Fact]
    public async Task DeviceCanConfigureTestAndDisableItsOwnReminder()
    {
        await using var fixture = await ReminderFixture.CreateAsync();
        using var anonymous = fixture.Api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(fixture.StatusPath)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await fixture.Device.GetAsync($"{ReminderFixture.Path}?deviceId={Guid.NewGuid():D}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Device.PutAsJsonAsync(ReminderFixture.Path,
            fixture.Request with { Endpoint = "https://fcm.googleapis.com.attacker.example/token" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await fixture.Device.PutAsJsonAsync(ReminderFixture.Path,
            fixture.Request with { DeviceId = Guid.NewGuid() })).StatusCode);

        var reminder = await fixture.SaveAsync();
        var status = await fixture.Device.GetFromJsonAsync<TodayReminderStatus>(fixture.StatusPath);
        Assert.Equal(reminder, status);
        Assert.Equal("08:00", status!.Time);
        Assert.Equal("Europe/Madrid", status.TimeZone);
        var action = new TodayReminderAction(fixture.Request.DeviceId, reminder.SubscriptionId!);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Device.PostAsJsonAsync(ReminderFixture.Path + "test", action)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await fixture.Device.PostAsJsonAsync(ReminderFixture.Path + "test", action)).StatusCode);
        Assert.Equal([(fixture.Request.DeviceId, true)], fixture.Sender.Deliveries);

        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Device.PostAsJsonAsync(ReminderFixture.Path + "disable", action)).StatusCode);
        Assert.Null((await fixture.Device.GetFromJsonAsync<TodayReminderStatus>(fixture.StatusPath))!.SubscriptionId);
        await using var scope = fixture.Api.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
        var disabled = await db.TodayPushReminders.FindAsync(fixture.Request.DeviceId);
        Assert.NotNull(disabled);
        Assert.Equal(string.Empty, disabled.Endpoint);
        Assert.Equal(string.Empty, disabled.P256dh);
        Assert.Equal(string.Empty, disabled.Auth);
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(HttpStatusCode.NoContent, await fixture.TickAsync());
        Assert.Single(fixture.Sender.Deliveries);
    }

    [Fact]
    public async Task DailyDispatchSkipsSyncedOutfitsAndNeverRepeatsAHandledDay()
    {
        await using var fixture = await ReminderFixture.CreateAsync();
        var reminder = await fixture.SaveAsync();
        Assert.Equal(HttpStatusCode.NotFound, await fixture.TickAsync("different-secret-for-the-test-runner"));
        Assert.Equal(HttpStatusCode.NoContent, await fixture.TickAsync());
        Assert.Empty(fixture.Sender.Deliveries);

        fixture.Clock.Advance(TimeSpan.FromMinutes(2));
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Sender.BeforeReturn = () => { sending.TrySetResult(); return release.Task; };
        var firstTick = fixture.TickAsync();
        try
        {
            await sending.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(HttpStatusCode.NoContent, await fixture.TickAsync().WaitAsync(TimeSpan.FromSeconds(10)));
        }
        finally { release.TrySetResult(); }
        Assert.Equal(HttpStatusCode.NoContent, await firstTick);
        fixture.Sender.BeforeReturn = null;
        Assert.Equal([(fixture.Request.DeviceId, false)], fixture.Sender.Deliveries);

        var action = new TodayReminderAction(fixture.Request.DeviceId, reminder.SubscriptionId!);
        Assert.Equal(HttpStatusCode.NoContent, (await fixture.Device.PostAsJsonAsync(ReminderFixture.Path + "disable", action)).StatusCode);
        await fixture.SaveAsync("08:05");
        fixture.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.NoContent, await fixture.TickAsync());
        Assert.Single(fixture.Sender.Deliveries);

        fixture.Clock.Advance(TimeSpan.FromDays(1));
        await fixture.RecordOutfitAsync(new DateOnly(2025, 4, 2));
        Assert.Equal(HttpStatusCode.NoContent, await fixture.TickAsync());
        Assert.Single(fixture.Sender.Deliveries);

        fixture.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.NoContent, await fixture.TickAsync());
        Assert.Equal(2, fixture.Sender.Deliveries.Count);
    }

    [Fact]
    public async Task ExpiredSubscriptionIsClearedAfterDispatch()
    {
        await using var fixture = await ReminderFixture.CreateAsync();
        await fixture.SaveAsync();
        fixture.Sender.Result = TodayPushDelivery.Expired;
        fixture.Clock.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal(HttpStatusCode.NoContent, await fixture.TickAsync());

        Assert.Single(fixture.Sender.Deliveries);
        Assert.Null((await fixture.Device.GetFromJsonAsync<TodayReminderStatus>(fixture.StatusPath))!.SubscriptionId);
    }

    [Fact]
    public void MadridClockChangesUseTheFirstValidTimeAndDoNotRepeatTheOverlap()
    {
        var madrid = TodayReminderSchedule.ResolveZone("Europe/Madrid");
        var spring = new DateTimeOffset(2026, 3, 29, 0, 0, 0, TimeSpan.Zero);
        var autumn = new DateTimeOffset(2026, 10, 25, 0, 0, 0, TimeSpan.Zero);

        Assert.Equal(spring.AddHours(1), TodayReminderSchedule.Next(spring, 150, madrid));
        Assert.Equal(autumn.AddMinutes(30), TodayReminderSchedule.Next(autumn, 150, madrid));
        Assert.Equal(autumn.AddDays(1).AddHours(1).AddMinutes(30),
            TodayReminderSchedule.Next(autumn.AddMinutes(45), 150, madrid, new DateOnly(2026, 10, 25)));
    }

    private sealed class RecordingSender : ITodayPushSender
    {
        public List<(Guid DeviceId, bool Test)> Deliveries { get; } = [];
        public TodayPushDelivery Result { get; set; } = TodayPushDelivery.Accepted;
        public Func<Task>? BeforeReturn { get; set; }

        public async Task<TodayPushDelivery> SendAsync(TodayPushReminderEntity reminder, bool test, CancellationToken ct)
        {
            Deliveries.Add((reminder.DeviceId, test));
            if (BeforeReturn is not null) await BeforeReturn().WaitAsync(ct);
            return Result;
        }
    }

    private sealed class ReminderFixture : IAsyncDisposable
    {
        public const string Path = "/api/today-reminder/";
        private const string Session = "reminder-test-device-session";
        private readonly string _dispatchSecret = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        private readonly ApiFactory _root = new();
        private readonly Guid _ownerId = Guid.NewGuid();
        public MutableClock Clock { get; } = new(new DateTimeOffset(2025, 4, 1, 5, 59, 0, TimeSpan.Zero));
        public RecordingSender Sender { get; } = new();
        public WebApplicationFactory<Program> Api { get; }
        public HttpClient Device { get; }
        public TodayReminderRequest Request { get; }
        public string StatusPath => $"{Path}?deviceId={Request.DeviceId:D}";

        private ReminderFixture()
        {
            using var key = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var parameters = key.ExportParameters(includePrivateParameters: true);
            var publicKey = WebEncoders.Base64UrlEncode([4, .. parameters.Q.X!, .. parameters.Q.Y!]);
            var config = new Dictionary<string, string?>
            {
                ["TodayPush:PublicKey"] = publicKey,
                ["TodayPush:PrivateKey"] = WebEncoders.Base64UrlEncode(parameters.D!),
                ["TodayPush:Subject"] = "mailto:wardrobe@example.com",
                ["TodayPush:DispatchSecret"] = _dispatchSecret
            };
            Api = _root.WithWebHostBuilder(builder =>
            {
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(config));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IClock>();
                    services.AddSingleton<IClock>(Clock);
                    services.RemoveAll<ITodayPushSender>();
                    services.AddSingleton<ITodayPushSender>(Sender);
                });
            });
            Device = Api.CreateClient();
            Device.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Session);
            Request = new(Guid.NewGuid(), "https://web.push.apple.com/test-subscription", publicKey,
                WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(16)), "08:00", "Europe/Madrid");
        }

        public static async Task<ReminderFixture> CreateAsync()
        {
            var fixture = new ReminderFixture();
            await fixture._root.ResetDatabaseAsync();
            await fixture._root.SeedDeviceSessionAsync(fixture._ownerId, fixture.Request.DeviceId, Session);
            return fixture;
        }

        public async Task<TodayReminderStatus> SaveAsync(string? time = null)
        {
            using var response = await Device.PutAsJsonAsync(Path, Request with { Time = time ?? Request.Time });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var status = await response.Content.ReadFromJsonAsync<TodayReminderStatus>();
            Assert.NotNull(status);
            Assert.NotNull(status.SubscriptionId);
            return status;
        }

        public async Task<HttpStatusCode> TickAsync(string? secret = null)
        {
            using var client = Api.CreateClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, Path + "dispatch");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret ?? _dispatchSecret);
            using var response = await client.SendAsync(request);
            return response.StatusCode;
        }

        public async Task RecordOutfitAsync(DateOnly date)
        {
            await using var scope = Api.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<WardrobeDbContext>();
            var look = new WearLookSnapshot(Guid.NewGuid(), date, ["W001", "W002"], null, null, 1, false);
            db.EntityStates.Add(new EntityStateEntity
            {
                OwnerId = _ownerId,
                EntityKind = SyncEntityKind.WearLook,
                EntityId = look.Id.ToString("D"),
                Version = 1,
                PayloadJson = JsonSerializer.Serialize(look, JsonSerializerOptions.Web)
            });
            await db.SaveChangesAsync();
        }

        public async ValueTask DisposeAsync()
        {
            Device.Dispose();
            await _root.DisposeAsync();
        }
    }
}
