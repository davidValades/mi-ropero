using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Wardrobe.Contracts;

namespace Wardrobe.Web.Components;

public partial class TodayNotificationsPanel : IAsyncDisposable
{
    private const string Endpoint = "api/today-reminder/";
    [Inject] private HttpClient Http { get; set; } = default!;
    [Inject] private IJSRuntime Javascript { get; set; } = default!;
    [Parameter, EditorRequired] public Guid DeviceId { get; set; }

    private sealed record BrowserState(bool Supported, bool Ready, string? Permission, string? SubscriptionId, string TimeZone);
    public sealed record BrowserSubscription(string Endpoint, string P256dh, string Auth, string SubscriptionId, string TimeZone);
    private sealed record ApiMessage(string? Message);

    private readonly CancellationTokenSource _lifetime = new();
    private IJSObjectReference? _module;
    private DotNetObjectReference<TodayNotificationsPanel>? _reference;
    private ElementReference _saveButton;
    private TodayReminderStatus? _server;
    private BrowserState? _browser;
    private string _time = "08:00";
    private string? _message;
    private bool _opened, _loading, _wired, _busy, _disposed;

    private bool IsActive => _server?.SubscriptionId is { } id && _browser is { Permission: "granted" } && id == _browser.SubscriptionId;
    private bool ValidTime => TimeOnly.TryParseExact(_time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private async Task OpenAsync()
    {
        if (_loading || _disposed) return;
        _opened = _loading = true;
        _wired = false;
        _message = null;
        _server = null;
        try
        {
            _server = await Http.GetFromJsonAsync<TodayReminderStatus>($"{Endpoint}?deviceId={DeviceId:D}", _lifetime.Token);
            if (_disposed || _server?.Available != true) return;
            _module ??= await Javascript.InvokeAsync<IJSObjectReference>("import", _lifetime.Token, "./js/today-notifications.js");
            _browser = await _module.InvokeAsync<BrowserState>("inspect", _lifetime.Token);
            _time = _server.Time ?? "08:00";
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or JSException or JsonException or OperationCanceledException)
        {
            _server = null;
            _message = error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized }
                ? "Vuelve a iniciar sesión para configurar los avisos."
                : "No se pudieron comprobar los avisos. Vuelve a intentarlo con conexión.";
        }
        finally { _loading = false; }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (_disposed || _loading || _wired || _server is not { Available: true, PublicKey: { } key } ||
            _browser is not { Supported: true, Ready: true, Permission: not "denied" } || _module is null) return;
        _wired = true;
        try
        {
            _reference ??= DotNetObjectReference.Create(this);
            await _module.InvokeVoidAsync("wire", _lifetime.Token, _saveButton, _reference, key);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (JSException)
        {
            _wired = false;
            _browser = _browser with { Ready = false };
        }
        if (!_disposed) StateHasChanged();
    }

    private void SetTime(ChangeEventArgs args) =>
        _time = TimeOnly.TryParse(args.Value?.ToString(), CultureInfo.InvariantCulture, out var time)
            ? time.ToString("HH:mm", CultureInfo.InvariantCulture)
            : string.Empty;

    [JSInvokable]
    public Task SubscriptionSelected(BrowserSubscription? selected, string permission) => InvokeAsync(async () =>
    {
        if (_disposed || _busy || _browser is null) return;
        if (selected is null)
        {
            _browser = _browser with { Permission = permission };
            _message = permission == "denied" ? null : "No se pudieron activar los avisos en este dispositivo.";
            StateHasChanged();
            return;
        }
        await RunAsync(async ct =>
        {
            using var response = await Http.PutAsJsonAsync(Endpoint,
                new TodayReminderRequest(DeviceId, selected.Endpoint, selected.P256dh, selected.Auth, _time, selected.TimeZone), ct);
            if (!await IsSuccessAsync(response, ct)) return;
            _server = await response.Content.ReadFromJsonAsync<TodayReminderStatus>(ct);
            _browser = _browser with { Permission = "granted", SubscriptionId = selected.SubscriptionId, TimeZone = selected.TimeZone };
            _message = "Hora del aviso guardada.";
        });
    });

    private Task SendTestAsync() => RunAsync(async ct =>
    {
        if (_server?.SubscriptionId is not { } id) return;
        using var response = await Http.PostAsJsonAsync(Endpoint + "test", new TodayReminderAction(DeviceId, id), ct);
        if (await IsSuccessAsync(response, ct)) _message = "Prueba enviada. Comprueba las notificaciones del dispositivo.";
        else if (response.StatusCode == HttpStatusCode.NotFound)
        {
            _server = _server with { SubscriptionId = null };
            if (_module is not null) await _module.InvokeVoidAsync("unsubscribe", ct);
        }
    });

    private Task DisableAsync() => RunAsync(async ct =>
    {
        if (_server?.SubscriptionId is not { } id) return;
        using var response = await Http.PostAsJsonAsync(Endpoint + "disable", new TodayReminderAction(DeviceId, id), ct);
        if (!await IsSuccessAsync(response, ct)) return;
        _server = _server with { SubscriptionId = null };
        _message = "Avisos desactivados en este dispositivo.";
        if (_module is not null && _browser?.SubscriptionId == id)
        {
            try { await _module.InvokeVoidAsync("unsubscribe", ct); }
            catch (JSException) { }
            _browser = _browser with { SubscriptionId = null };
        }
    });

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (_busy || _disposed) return;
        _busy = true;
        _message = null;
        StateHasChanged();
        try { await action(_lifetime.Token); }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) when (error is HttpRequestException or JSException or JsonException or OperationCanceledException)
        { _message = "No se pudo completar el cambio. Vuelve a intentarlo con conexión."; }
        finally
        {
            _busy = false;
            if (!_disposed) StateHasChanged();
        }
    }

    private async Task<bool> IsSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return true;
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            _message = "Vuelve a iniciar sesión para configurar los avisos.";
        else if (response.Content.Headers.ContentType?.MediaType == "application/json")
            _message = (await response.Content.ReadFromJsonAsync<ApiMessage>(ct))?.Message;
        _message ??= "No se pudo completar el cambio. Vuelve a intentarlo.";
        return false;
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        _lifetime.Cancel();
        try
        {
            if (_module is null) return;
            if (_wired) await _module.InvokeVoidAsync("unwire", _saveButton);
            await _module.DisposeAsync();
        }
        catch (JSException) { }
        finally { _reference?.Dispose(); _lifetime.Dispose(); }
    }
}
