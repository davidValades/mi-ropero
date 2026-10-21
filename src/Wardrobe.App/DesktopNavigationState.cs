namespace Wardrobe.App;

public enum DesktopSection
{
    Today,
    Wardrobe,
    Outfits,
    Favorites,
    Statistics,
    Settings
}

public sealed record DesktopNavigationState(DesktopSection Section, bool IsManaging, long Generation);

public sealed class DesktopNavigationCoordinator : IDisposable
{
    private readonly object _gate = new();
    private CancellationTokenSource _activeCancellation = new();
    private DesktopNavigationState _state = new(DesktopSection.Today, false, 0);
    private bool _disposed;

    public DesktopNavigationState State { get { lock (_gate) return _state; } }
    public CancellationToken ActiveToken { get { lock (_gate) return _activeCancellation.Token; } }

    public DesktopNavigationState Navigate(DesktopSection section, bool? isManaging = null)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            _activeCancellation.Cancel();
            _activeCancellation.Dispose();
            _activeCancellation = new CancellationTokenSource();
            _state = new DesktopNavigationState(section, isManaging ?? _state.IsManaging, _state.Generation + 1);
            return _state;
        }
    }

    public bool IsCurrent(long generation)
    {
        lock (_gate) return !_disposed && _state.Generation == generation && !_activeCancellation.IsCancellationRequested;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _activeCancellation.Cancel();
            _activeCancellation.Dispose();
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DesktopNavigationCoordinator));
    }
}
