namespace Wardrobe.App;

public enum DesktopStartupState { NotStarted, Starting, Ready, Failed, Stopped }

/// <summary>Owned by the window; coalesces startup, supports retry and rejects late completion after close.</summary>
public sealed class DesktopStartupCoordinator(Func<CancellationToken, Task> initialize) : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _pending;
    private bool _disposed;
    public DesktopStartupState State { get; private set; }
    public Task InitializeAsync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (State == DesktopStartupState.Ready) return Task.CompletedTask;
        if (_pending is not null) return _pending;
        State = DesktopStartupState.Starting;
        return _pending = RunAsync();
    }
    private async Task RunAsync()
    {
        // Publish _pending before running even a synchronously failing initializer.
        await Task.Yield();
        var token = _lifetime.Token;
        try
        {
            token.ThrowIfCancellationRequested();
            await initialize(token);
            token.ThrowIfCancellationRequested();
            State = DesktopStartupState.Ready;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { State = DesktopStartupState.Stopped; throw; }
        catch { State = DesktopStartupState.Failed; throw; }
        finally { _pending = null; }
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true; State = DesktopStartupState.Stopped; _lifetime.Cancel();
        // The token source remains alive until a pending initializer has observed cancellation.
        if (_pending is null) _lifetime.Dispose();
        else _ = _pending.ContinueWith(_ => _lifetime.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
