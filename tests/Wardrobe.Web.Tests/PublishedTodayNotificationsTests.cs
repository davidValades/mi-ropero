using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Playwright;
using Wardrobe.Contracts;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed partial class PublishedPwaOfflineTests
{
    [Fact]
    public async Task TodayNotificationsCanBeEnabledTestedAndDisabledFromMobileSettings()
    {
        await WithLoadingPage(async (page, _, _) =>
        {
            const string endpoint = "https://web.push.apple.com/playwright";
            var subscriptionId = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)));
            var status = new TodayReminderStatus(true, "BA", null, null, null);
            var requests = new List<(string Method, Uri Url, string? Body)>();
            await page.RouteAsync("**/api/today-reminder/**", async route =>
            {
                var request = route.Request;
                var url = new Uri(request.Url);
                requests.Add((request.Method, url, request.PostData));
                if (request.Method == "PUT")
                    status = status with { SubscriptionId = subscriptionId, Time = "09:30", TimeZone = "Europe/Madrid" };
                await route.FulfillAsync(request.Method == "POST" ? new() { Status = 204 }
                    : new() { Status = 200, ContentType = "application/json", Body = JsonSerializer.Serialize(status, JsonSerializerOptions.Web) });
            });
            await page.EvaluateAsync("""
                endpoint => {
                    const state = window.pushTest = { subscribes: 0, unsubscribes: 0, duringClick: false };
                    let current = null;
                    Object.defineProperty(globalThis, 'PushManager', { value: function PushManager() {}, configurable: true });
                    Object.defineProperty(Notification, 'permission', { get: () => current ? 'granted' : 'default', configurable: true });
                    Object.defineProperty(navigator.serviceWorker, 'getRegistration', { configurable: true, value: async () => ({
                        active: {},
                        pushManager: {
                            getSubscription: async () => current,
                            subscribe: options => {
                                state.subscribes++;
                                state.duringClick = navigator.userActivation.isActive && options.userVisibleOnly &&
                                    options.applicationServerKey[0] === 4;
                                current = {
                                    endpoint,
                                    toJSON: () => ({ endpoint, keys: { p256dh: 'client-public-key', auth: 'client-auth-key' } }),
                                    unsubscribe: async () => { current = null; state.unsubscribes++; return true; }
                                };
                                return Promise.resolve(current);
                            }
                        }
                    }) });
                }
                """, endpoint);

            await page.GetByRole(AriaRole.Link, new() { Name = "Ajustes", Exact = true }).ClickAsync();
            var panel = page.Locator(".today-notifications");
            await panel.GetByRole(AriaRole.Button, new() { Name = "Configurar avisos" }).ClickAsync();
            var activate = panel.GetByRole(AriaRole.Button, new() { Name = "Activar avisos" });
            await Assertions.Expect(activate).ToBeEnabledAsync();
            Assert.Equal(0, await page.EvaluateAsync<int>("pushTest.subscribes"));
            var get = Assert.Single(requests);
            Assert.Equal("GET", get.Method);
            Assert.StartsWith("?deviceId=", get.Url.Query);

            await panel.GetByLabel("Hora del aviso").FillAsync("09:30");
            await activate.ClickAsync();
            await Assertions.Expect(panel.GetByText("Hora del aviso guardada.")).ToBeVisibleAsync();
            Assert.True(await page.EvaluateAsync<bool>("pushTest.duringClick"));
            var save = JsonSerializer.Deserialize<TodayReminderRequest>(requests[1].Body!, JsonSerializerOptions.Web);
            Assert.NotNull(save);
            Assert.Equal($"?deviceId={save.DeviceId:D}", get.Url.Query);
            Assert.Equal(endpoint, save.Endpoint);
            Assert.Equal("09:30", save.Time);

            await panel.GetByRole(AriaRole.Button, new() { Name = "Enviar prueba" }).ClickAsync();
            await Assertions.Expect(panel.GetByText("Prueba enviada.", new() { Exact = false })).ToBeVisibleAsync();
            Assert.EndsWith("/test", requests[2].Url.AbsolutePath);

            await panel.GetByRole(AriaRole.Button, new() { Name = "Desactivar avisos" }).ClickAsync();
            await Assertions.Expect(panel.GetByText("Avisos desactivados en este dispositivo.")).ToBeVisibleAsync();
            await Assertions.Expect(activate).ToBeEnabledAsync();
            Assert.EndsWith("/disable", requests[3].Url.AbsolutePath);
            Assert.Equal(1, await page.EvaluateAsync<int>("pushTest.unsubscribes"));
        });
    }
}
