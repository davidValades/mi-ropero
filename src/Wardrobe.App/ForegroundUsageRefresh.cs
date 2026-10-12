namespace Wardrobe.App;

// Called on the UI dispatcher. Unchanged ticks inspect only clock/cached deadline;
// the full catalog and Today work live behind the awaited callback.
public sealed class ForegroundUsageRefresh(TimeProvider clock, Func<bool> canRefresh,
    Func<Task> refresh, Action<Exception> reportFailure)
{
    private DateOnly _day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
    private DateTimeOffset? _availabilityDeadline;
    private Task? _running;

    public void ScheduleAvailability(DateTimeOffset? deadline) => _availabilityDeadline = deadline;

    public Task RefreshAsync()
    {
        if (_running is not null) return _running;
        if (!canRefresh() || !Relevant()) return Task.CompletedTask;
        return _running = RunAsync();
    }

    private bool Relevant() => _day != DateOnly.FromDateTime(clock.GetLocalNow().DateTime) ||
        _availabilityDeadline is { } deadline && clock.GetUtcNow() >= deadline;

    private async Task RunAsync()
    {
        // Yield before assigning/completing _running, including synchronous fake/offline callbacks.
        await Task.Yield();
        try
        {
            while (canRefresh() && Relevant())
            {
                var previousDay = _day; var previousDeadline = _availabilityDeadline;
                _day = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                if (_availabilityDeadline <= clock.GetUtcNow()) _availabilityDeadline = null;
                try { await refresh(); }
                catch (Exception ex)
                {
                    // Retain the relevant change for a later foreground retry, never spin after failure.
                    _day = previousDay;
                    if (_availabilityDeadline is null) _availabilityDeadline = previousDeadline;
                    reportFailure(ex);
                    return;
                }
                // A date/deadline change during the await is coalesced into one serialized follow-up.
            }
        }
        finally { _running = null; }
    }
}
