using System.IO;
using Wardrobe.App.Today;
using Wardrobe.Today.Models;

internal static partial class Program
{
    private static void RunDesktopWeatherChecks()
    {
        var api = new FakeDesktopLocation(); var clock = new DesktopDeadlineClock();
        var environment = new DesktopWeatherEnvironment(api, clock);
        Require(api.PermissionCalls == 0 && api.PositionCalls == 0, "Constructing native weather never requests location");
        environment.PermitPermissionRequest();
        var position = environment.GetPositionAsync(default).GetAwaiter().GetResult();
        Require(position.Cell == new GeoCell(40.4, -3.7) && api.PermissionCalls == 1, "Explicit native action requests permission and rounds to one decimal");
        environment.GetPositionAsync(default).GetAwaiter().GetResult();
        Require(api.PermissionCalls == 1, "Previously permitted position reuse does not request permission again");
        api.Access = NativeLocationAccess.Denied; environment.PermitPermissionRequest();
        Require(environment.GetPositionAsync(default).GetAwaiter().GetResult().Problem == GeolocationProblem.Denied, "Denied native permission has a manual-city fallback reason");
        api.Access = NativeLocationAccess.Allowed; api.Position = (double.NaN, 0);
        Require(environment.GetPositionAsync(default).GetAwaiter().GetResult().Problem == GeolocationProblem.Invalid, "Invalid native coordinates never become a guessed location");
        api.Unsupported = true;
        Require(environment.GetPositionAsync(default).GetAwaiter().GetResult().Problem == GeolocationProblem.Unsupported, "Unsupported native API has a distinct fallback");
        api.Unsupported = false; api.Pending = new TaskCompletionSource<(double Latitude, double Longitude)>();
        var pending = environment.GetPositionAsync(default); clock.Expire();
        Require(pending.GetAwaiter().GetResult().Problem == GeolocationProblem.Timeout, "Native deadline expires even if a provider ignores cancellation");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { environment.GetPositionAsync(cancelled.Token).GetAwaiter().GetResult(); throw new InvalidOperationException("Expected cancellation"); }
        catch (OperationCanceledException) { }
        Require(environment.GetDateAsync("Europe/Madrid", DateTimeOffset.Parse("2026-10-05T22:30:00Z"), default).GetAwaiter().GetResult() == new DateOnly(2026, 10, 6),
            "Native day uses the forecast zone rather than UTC day");
        Require(environment.GetDateAsync("invalid-zone", DateTimeOffset.UtcNow, default).GetAwaiter().GetResult() is null, "Invalid time zone cannot guide current clothes");
        Console.WriteLine("PASS: Native weather facade consent, precision, denied/unsupported/invalid/timeout/cancellation and time-zone checks.");
    }
}

internal sealed class FakeDesktopLocation : INativeGeolocationApi
{
    public int PermissionCalls, PositionCalls;
    public NativeLocationAccess Access = NativeLocationAccess.Allowed;
    public (double Latitude, double Longitude) Position = (40.416775, -3.70379);
    public bool Unsupported;
    public TaskCompletionSource<(double Latitude, double Longitude)>? Pending;
    public Task<NativeLocationAccess> RequestAccessAsync(CancellationToken ct) { PermissionCalls++; return Task.FromResult(Access); }
    public Task<(double Latitude, double Longitude)> GetPositionAsync(CancellationToken ct)
    {
        PositionCalls++; if (Unsupported) throw new NotSupportedException(); return Pending?.Task ?? Task.FromResult(Position);
    }
}
internal sealed class DesktopDeadlineClock : TimeProvider
{
    private TimerCallback? _callback; private object? _state;
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    { _callback = callback; _state = state; return new DeadlineTimer(); }
    public void Expire() => _callback?.Invoke(_state);
    private sealed class DeadlineTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
