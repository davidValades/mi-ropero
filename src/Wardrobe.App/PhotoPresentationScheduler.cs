namespace Wardrobe.App;

/// <summary>
/// Serializa la preparación de miniaturas y conserva únicamente la solicitud más reciente.
/// Evita que los cambios de diseño de WPF inicien varias decodificaciones del mismo lote.
/// </summary>
public sealed class PhotoPresentationScheduler : IDisposable
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _serial = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private CancellationTokenSource? _active;
    private bool _disposed;

    public async Task ScheduleAsync(Func<CancellationToken, Task> prepareAsync)
    {
        ArgumentNullException.ThrowIfNull(prepareAsync);

        CancellationTokenSource request;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _active?.Cancel();
            request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
            _active = request;
        }

        try
        {
            await _serial.WaitAsync(request.Token);
            try
            {
                request.Token.ThrowIfCancellationRequested();
                await prepareAsync(request.Token);
            }
            finally
            {
                _serial.Release();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // Una petición más nueva sustituye a esta; no es un error de presentación.
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_active, request)) _active = null;
            }
            request.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _active?.Cancel();
            _lifetime.Cancel();
        }
    }
}
