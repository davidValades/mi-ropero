using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wardrobe.Contracts;
using Wardrobe.Web.Auth;
using Wardrobe.Web.Offline;
using Wardrobe.Web.Pages;
using Wardrobe.Web.Tests.Fakes;
using Xunit;

namespace Wardrobe.Web.Tests;

public sealed class PasswordSignInTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HttpPasswordSignInUsesBrowserContractWithoutBearer(bool renewing)
    {
        var password = " " + Guid.NewGuid().ToString("N") + " ";
        Guid? existingDeviceId = renewing ? Guid.NewGuid() : null;
        var session = Session(existingDeviceId);
        using var http = Client(async (request, ct) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("/api/auth/password", request.RequestUri!.AbsolutePath);
            Assert.Null(request.Headers.Authorization);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal(new[] { "deviceName", "existingDeviceId", "password" },
                body.RootElement.EnumerateObject().Select(property => property.Name).Order().ToArray());
            Assert.Equal(password, body.RootElement.GetProperty("password").GetString());
            Assert.Equal("Este navegador", body.RootElement.GetProperty("deviceName").GetString());
            if (existingDeviceId.HasValue)
                Assert.Equal(existingDeviceId, body.RootElement.GetProperty("existingDeviceId").GetGuid());
            else
                Assert.Equal(JsonValueKind.Null, body.RootElement.GetProperty("existingDeviceId").ValueKind);
            return Success(session);
        });

        var result = await new HttpIdentityApiClient(http)
            .SignInWithPasswordAsync(password, "Este navegador", existingDeviceId, default);

        Assert.Equal(session, result);
        Assert.Null(result.DeviceToken);
    }

    [Theory]
    [InlineData(401, "password_incorrect", "La contraseña no es correcta.")]
    [InlineData(429, "password_locked", "Demasiados intentos. Espera unos minutos y vuelve a intentarlo.")]
    [InlineData(503, "password_unavailable", "La entrada con contraseña no está disponible.")]
    public async Task RejectedPasswordPreservesLocalWardrobeAndErrorContract(int status, string code, string message)
    {
        var store = await PendingStore();
        var before = store.RawJson;
        using var http = Client((_, _) => Task.FromResult(Failure(status, code, message)));
        var authentication = new WebAuthenticationState(new HttpIdentityApiClient(http), new NoPasskeys(), store);

        var error = await Assert.ThrowsAsync<IdentityApiException>(() =>
            authentication.SignInWithPasswordAsync(Guid.NewGuid().ToString("N"), default));

        Assert.Equal(code, error.Code);
        Assert.Equal(message, error.Message);
        Assert.Equal(before, store.RawJson);
    }

    [Fact]
    public async Task NewBrowserPasswordSignInNeedsNoPasskeyAndStoresNoCredentials()
    {
        var password = Guid.NewGuid().ToString("N");
        var session = Session();
        var store = new FakeLocalWardrobeStore();
        using var http = Client((_, _) => Task.FromResult(Success(session)));
        var authentication = new WebAuthenticationState(new HttpIdentityApiClient(http), new NoPasskeys(), store);

        Assert.Equal(session, await authentication.SignInWithPasswordAsync(password, default));

        var local = await store.ReadAsync(default);
        Assert.Equal(session.DeviceId, local.DeviceId);
        Assert.True(local.IsOfflineEligible);
        Assert.Equal(AuthenticationAvailability.Authenticated, await authentication.GetAvailabilityAsync(default));
        Assert.DoesNotContain(password, store.RawJson);
        Assert.DoesNotContain("deviceToken", store.RawJson, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PasswordSignInReusesLocalDeviceAndPreservesPendingOperations(bool replaceDevice)
    {
        var store = await PendingStore();
        var before = await store.ReadAsync(default);
        var session = Session(replaceDevice ? null : before.DeviceId);
        using var http = Client(async (request, ct) =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            Assert.Equal(before.DeviceId, body.RootElement.GetProperty("existingDeviceId").GetGuid());
            Assert.Equal("Este navegador", body.RootElement.GetProperty("deviceName").GetString());
            return Success(session);
        });
        var authentication = new WebAuthenticationState(new HttpIdentityApiClient(http), new NoPasskeys(), store);

        await authentication.SignInWithPasswordAsync(Guid.NewGuid().ToString("N"), default);

        var after = await store.ReadAsync(default);
        Assert.True(after.IsOfflineEligible);
        Assert.Equal(session.DeviceId, after.DeviceId);
        Assert.Equal(before.Cursor, after.Cursor);
        Assert.Equal(before.Outfits["O001"], after.Outfits["O001"]);
        Assert.Equal(before.Garments["W001"], after.Garments["W001"]);
        Assert.Equal(before.PendingBasePayloads, after.PendingBasePayloads);
        Assert.Equal(Assert.Single(before.Outbox) with { DeviceId = session.DeviceId }, Assert.Single(after.Outbox));
    }

    [Fact]
    public async Task PasswordSignInRetriesCasWithoutLosingConcurrentLocalOperation()
    {
        var inner = await PendingStore();
        var concurrent = WebFixtures.SavedOutfitOperation() with
        {
            OperationId = Guid.NewGuid(), EntityId = "O002",
            PayloadJson = JsonSerializer.Serialize(new OutfitSnapshot("O002", "Otro conjunto", ["W001"], false, 0))
        };
        var store = new ConcurrentWriteStore(inner, concurrent);
        var session = Session();
        using var http = Client((_, _) => Task.FromResult(Success(session)));
        var authentication = new WebAuthenticationState(new HttpIdentityApiClient(http), new NoPasskeys(), store);

        await authentication.SignInWithPasswordAsync(Guid.NewGuid().ToString("N"), default);

        var after = await inner.ReadAsync(default);
        Assert.Equal(2, store.SaveAttempts);
        Assert.True(after.IsOfflineEligible);
        Assert.Equal(session.DeviceId, after.DeviceId);
        Assert.Equal(2, after.Outbox.Count);
        Assert.Contains(WebFixtures.SavedOutfitOperation() with { DeviceId = session.DeviceId }, after.Outbox);
        Assert.Contains(concurrent with { DeviceId = session.DeviceId }, after.Outbox);
        Assert.Equal("Guardado durante el acceso", after.Outfits["O001"].Name);
    }

    [Fact]
    public async Task OldIdentityClientsLeavePasswordSignInDisabled()
    {
        IIdentityApiClient api = new FakeWardrobeApiClient();

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            api.SignInWithPasswordAsync(Guid.NewGuid().ToString("N"), "Este navegador", null, default));
    }

    [Fact]
    public async Task PasswordFormStartsEmptyAndKeepsAlternativeAccess()
    {
        using var http = Client((_, _) => throw new InvalidOperationException("Rendering must not sign in."));
        await WithSignIn(http, async (component, _, html) =>
        {
            Assert.Equal(string.Empty, PasswordField(component).GetValue(component));
            var markup = WebUtility.HtmlDecode(html());
            Assert.Contains("type=\"password\"", markup);
            Assert.Contains("autocomplete=\"current-password\"", markup);
            Assert.DoesNotContain("inputmode=\"numeric\"", markup);
            Assert.Contains("Entrar con contraseña", markup);
            Assert.Contains("Entrar con passkey", markup);
            Assert.True(markup.IndexOf("Entrar con contraseña", StringComparison.Ordinal) <
                        markup.IndexOf("Entrar con passkey", StringComparison.Ordinal));
            Assert.Contains("href=\"/emparejar\"", markup);
            Assert.Contains("href=\"/recover\"", markup);
            await Task.CompletedTask;
        });
    }

    [Fact]
    public async Task PasswordFormPreventsDuplicateRequestsAndClearsPasswordAfterSuccess()
    {
        var reply = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = 0;
        var password = Guid.NewGuid().ToString("N");
        using var http = Client((_, _) => { requests++; return reply.Task; });
        await WithSignIn(http, async (component, _, html) =>
        {
            SetPassword(component, password);
            var first = InvokePasswordSubmit(component);
            Assert.Matches("<input(?=[^>]*id=\"signin-password\")(?=[^>]*disabled)[^>]*>", html());
            Assert.Matches("<button(?=[^>]*type=\"submit\")(?=[^>]*disabled)[^>]*>", html());
            await InvokePasswordSubmit(component);
            Assert.Equal(1, requests);
            reply.SetResult(Success(Session()));
            await first;
            Assert.Equal(string.Empty, PasswordField(component).GetValue(component));
            Assert.DoesNotContain(password, html());
            Assert.Contains("Abrir mi armario", WebUtility.HtmlDecode(html()));
            Assert.Contains("href=\"/armario\"", html());
            await Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(401, "password_incorrect", "La contraseña no es correcta.")]
    [InlineData(429, "password_locked", "Demasiados intentos. Espera unos minutos y vuelve a intentarlo.")]
    [InlineData(503, "password_unavailable", "La entrada con contraseña no está disponible. Inténtalo más tarde.")]
    [InlineData(500, "unexpected_diagnostic", "No se ha podido entrar. Vuelve a intentarlo.")]
    public async Task PasswordFormShowsSafeSpanishErrorsAndClearsPassword(int status, string code, string expected)
    {
        var password = Guid.NewGuid().ToString("N");
        using var http = Client((_, _) => Task.FromResult(Failure(status, code, "private-server-diagnostic")));
        await WithSignIn(http, async (component, _, html) =>
        {
            SetPassword(component, password);
            await InvokePasswordSubmit(component);
            Assert.Equal(string.Empty, PasswordField(component).GetValue(component));
            var markup = WebUtility.HtmlDecode(html());
            Assert.Contains("role=\"alert\"", markup);
            Assert.Contains(expected, markup);
            Assert.DoesNotContain("private-server-diagnostic", markup);
            Assert.DoesNotContain(password, markup);
        });
    }

    [Fact]
    public async Task ExhaustedLocalSaveNeverReportsSuccessfulPasswordSignIn()
    {
        var inner = await PendingStore();
        var before = inner.RawJson;
        var store = new ContendedStore(inner);
        using var http = Client((_, _) => Task.FromResult(Success(Session())));
        var authentication = new WebAuthenticationState(new HttpIdentityApiClient(http), new NoPasskeys(), store);
        await Assert.ThrowsAsync<LocalStoreContentionException>(() => authentication.SignInWithPasswordAsync("synthetic-password", default));
        Assert.Equal(5, store.SaveAttempts);
        Assert.Equal(before, inner.RawJson);

        await WithSignIn(http, async (component, _, html) =>
        {
            SetPassword(component, "synthetic-password");
            await InvokePasswordSubmit(component);
            Assert.Equal(10, store.SaveAttempts);
            Assert.Equal(before, inner.RawJson);
            Assert.DoesNotContain("Abrir mi armario", WebUtility.HtmlDecode(html()));
            Assert.Contains("No se ha podido entrar. Vuelve a intentarlo.", WebUtility.HtmlDecode(html()));
            Assert.Equal(string.Empty, PasswordField(component).GetValue(component));
            store.Reject = false;
            SetPassword(component, "synthetic-password");
            await InvokePasswordSubmit(component);
            Assert.Contains("Abrir mi armario", WebUtility.HtmlDecode(html()));
            var pending = Assert.Single((await inner.ReadAsync(default)).Outbox);
            Assert.Equal(WebFixtures.SavedOutfitOperation().OperationId, pending.OperationId);
        }, store);
    }

    [Theory]
    [InlineData("unsupported", "La entrada con contraseña no está disponible. Inténtalo más tarde.")]
    [InlineData("network", "Necesitas conexión para entrar con contraseña. Comprueba la conexión e inténtalo de nuevo.")]
    [InlineData("storage", "No se ha podido entrar. Vuelve a intentarlo.")]
    public async Task PasswordFormRecoversFromNonApiFailuresWithoutDisclosingCredentials(string failure, string expected)
    {
        var password = Guid.NewGuid().ToString("N");
        var store = await PendingStore();
        var before = store.RawJson;
        var first = true;
        using var http = Client((_, _) =>
        {
            if (first)
            {
                first = false;
                if (failure == "unsupported") throw new NotSupportedException("private-diagnostic:" + password);
                if (failure == "network") throw new HttpRequestException("private-diagnostic:" + password);
            }
            return Task.FromResult(Success(Session()));
        });
        store.FailWrites = failure == "storage";
        await WithSignIn(http, async (component, _, html) =>
        {
            SetPassword(component, password);
            await InvokePasswordSubmit(component);
            var markup = WebUtility.HtmlDecode(html());
            Assert.Contains(expected, markup);
            Assert.DoesNotContain(password, markup);
            Assert.DoesNotContain("private-diagnostic", markup);
            Assert.DoesNotContain("Abrir mi armario", markup);
            Assert.Equal(string.Empty, PasswordField(component).GetValue(component));
            Assert.Equal(before, store.RawJson);
            store.FailWrites = false;
            SetPassword(component, password);
            await InvokePasswordSubmit(component);
            Assert.Contains("Abrir mi armario", WebUtility.HtmlDecode(html()));
            Assert.Equal(string.Empty, PasswordField(component).GetValue(component));
        }, store);
    }

    private static async Task WithSignIn(HttpClient http, Func<SignIn, HtmlRenderer, Func<string>, Task> test,
        ILocalWardrobeStore? store = null)
    {
        var activator = new SignInActivator();
        var authentication = new WebAuthenticationState(new HttpIdentityApiClient(http), new NoPasskeys(), store ?? new FakeLocalWardrobeStore());
        await using var services = new ServiceCollection().AddLogging().AddSingleton(authentication)
            .AddSingleton<IComponentActivator>(activator).BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var rendered = await renderer.RenderComponentAsync<SignIn>();
            await test(activator.Component!, renderer, rendered.ToHtmlString);
        });
    }

    // Static HtmlRenderer has no DOM event API; use the component's actual handler
    // through Blazor's event pipeline so its async state changes trigger rendering.
    private static Task InvokePasswordSubmit(SignIn component)
    {
        var method = typeof(SignIn).GetMethod("SignInWithPasswordAsync", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return EventCallback.Factory.Create(component, () => (Task)method.Invoke(component, null)!).InvokeAsync();
    }

    private static FieldInfo PasswordField(SignIn component)
    {
        var field = component.GetType().GetField("_password", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(field);
        return field;
    }

    private static void SetPassword(SignIn component, string password) => PasswordField(component).SetValue(component, password);

    private static async Task<FakeLocalWardrobeStore> PendingStore()
    {
        var store = new FakeLocalWardrobeStore();
        var operation = WebFixtures.SavedOutfitOperation();
        await store.SaveSnapshotAsync(WebFixtures.EditingWardrobe() with
        {
            IsOfflineEligible = false, Cursor = 12, Outbox = [operation],
            PendingBasePayloads = new Dictionary<Guid, string> { [operation.OperationId] = operation.PayloadJson }
        }, default);
        return store;
    }

    private static BrowserSession Session(Guid? deviceId = null) => new(Guid.NewGuid(), deviceId ?? Guid.NewGuid(),
        new DateTimeOffset(2026, 12, 2, 10, 0, 0, TimeSpan.Zero), null);

    private static HttpClient Client(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handle) =>
        new(new DelegateHandler(handle)) { BaseAddress = new Uri("https://localhost") };

    private static HttpResponseMessage Success(BrowserSession session) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(session) };

    private static HttpResponseMessage Failure(int status, string code, string message) =>
        new((HttpStatusCode)status) { Content = JsonContent.Create(new { code, message }) };

    private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handle(request, cancellationToken);
    }

    private sealed class NoPasskeys : IPasskeyBrowser
    {
        public Task<PasskeyBrowserResponse> CreateAsync(string options, CancellationToken ct) => throw new InvalidOperationException("Password sign-in must not create a passkey.");
        public Task<PasskeyBrowserResponse> GetAsync(string options, CancellationToken ct) => throw new InvalidOperationException("Password sign-in must not request a passkey.");
    }

    private sealed class SignInActivator : IComponentActivator
    {
        public SignIn? Component { get; private set; }
        public IComponent CreateInstance(Type type)
        {
            var component = (IComponent)Activator.CreateInstance(type)!;
            if (component is SignIn signIn) Component = signIn;
            return component;
        }
    }

    private sealed class ConcurrentWriteStore(FakeLocalWardrobeStore inner, SyncOperation concurrent) : ILocalWardrobeStore
    {
        public int SaveAttempts { get; private set; }
        public async Task<bool> TrySaveSnapshotAsync(LocalWardrobeState expected, LocalWardrobeState next, CancellationToken ct)
        {
            if (++SaveAttempts == 1)
            {
                var latest = await inner.ReadAsync(ct);
                var outfits = latest.Outfits.ToDictionary(pair => pair.Key, pair => pair.Value);
                outfits["O001"] = outfits["O001"] with { Name = "Guardado durante el acceso" };
                await inner.SaveSnapshotAsync(latest with { Outfits = outfits, Outbox = [.. latest.Outbox, concurrent] }, ct);
            }
            return await inner.TrySaveSnapshotAsync(expected, next, ct);
        }
        public Task<LocalWardrobeState> ReadAsync(CancellationToken ct) => inner.ReadAsync(ct);
        public Task SaveSnapshotAsync(LocalWardrobeState state, CancellationToken ct) => inner.SaveSnapshotAsync(state, ct);
        public Task EnqueueAsync(SyncOperation operation, CancellationToken ct) => inner.EnqueueAsync(operation, ct);
        public Task<IReadOnlyList<SyncOperation>> GetOutboxAsync(CancellationToken ct) => inner.GetOutboxAsync(ct);
        public Task MarkAppliedAsync(IEnumerable<Guid> ids, long cursor, CancellationToken ct) => inner.MarkAppliedAsync(ids, cursor, ct);
        public Task ApplyRemoteAsync(IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull, CancellationToken ct) => inner.ApplyRemoteAsync(receipts, pull, ct);
        public Task ClearForSignOutAsync(CancellationToken ct) => inner.ClearForSignOutAsync(ct);
    }

    private sealed class ContendedStore(FakeLocalWardrobeStore inner) : ILocalWardrobeStore
    {
        public int SaveAttempts { get; private set; }
        public bool Reject { get; set; } = true;
        public Task<bool> TrySaveSnapshotAsync(LocalWardrobeState expected, LocalWardrobeState next, CancellationToken ct)
        {
            SaveAttempts++;
            return Reject ? Task.FromResult(false) : inner.TrySaveSnapshotAsync(expected, next, ct);
        }
        public Task<LocalWardrobeState> ReadAsync(CancellationToken ct) => inner.ReadAsync(ct);
        public Task SaveSnapshotAsync(LocalWardrobeState state, CancellationToken ct) => inner.SaveSnapshotAsync(state, ct);
        public Task EnqueueAsync(SyncOperation op, CancellationToken ct) => inner.EnqueueAsync(op, ct);
        public Task<IReadOnlyList<SyncOperation>> GetOutboxAsync(CancellationToken ct) => inner.GetOutboxAsync(ct);
        public Task MarkAppliedAsync(IEnumerable<Guid> ids, long cursor, CancellationToken ct) => inner.MarkAppliedAsync(ids, cursor, ct);
        public Task ApplyRemoteAsync(IReadOnlyList<SyncOperationReceipt> receipts, SyncPullResponse pull, CancellationToken ct) => inner.ApplyRemoteAsync(receipts, pull, ct);
        public Task ClearForSignOutAsync(CancellationToken ct) => inner.ClearForSignOutAsync(ct);
    }
}
