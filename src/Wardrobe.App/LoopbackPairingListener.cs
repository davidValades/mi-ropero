using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Wardrobe.App;

public sealed record LoopbackPairingCallback(string Code, string State);

public sealed class LoopbackPairingListener : IDisposable
{
    private readonly HttpListener _listener = new();
    private bool _started;

    public Uri CreateLoopbackUri(string state)
    {
        if (string.IsNullOrWhiteSpace(state)) throw new ArgumentException("El estado de emparejamiento es obligatorio.", nameof(state));
        if (_started) throw new InvalidOperationException("El receptor local ya está activo.");

        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        var callback = new Uri($"http://127.0.0.1:{port}/mi-ropero-pairing/");
        _listener.Prefixes.Add(callback.AbsoluteUri);
        _listener.Start();
        _started = true;
        return callback;
    }

    public async Task<LoopbackPairingCallback> WaitForCompletionAsync(CancellationToken cancellationToken)
    {
        if (!_started) throw new InvalidOperationException("El receptor local todavía no está activo.");
        var context = await _listener.GetContextAsync().WaitAsync(cancellationToken);
        try
        {
            var code = context.Request.QueryString["code"];
            var state = context.Request.QueryString["state"];
            await WriteCompletionPageAsync(context.Response, cancellationToken);
            if (string.IsNullOrWhiteSpace(code) || string.IsNullOrWhiteSpace(state))
                throw new UnauthorizedAccessException("La respuesta de emparejamiento no contiene los datos esperados.");
            return new LoopbackPairingCallback(code, state);
        }
        finally
        {
            context.Response.Close();
            _listener.Stop();
            _started = false;
        }
    }

    public void Dispose()
    {
        if (_listener.IsListening) _listener.Stop();
        _listener.Close();
    }

    private static async Task WriteCompletionPageAsync(HttpListenerResponse response, CancellationToken cancellationToken)
    {
        const string page = "<!doctype html><html lang=\"es\"><meta charset=\"utf-8\"><title>Mi Ropero</title><body><p>Emparejamiento recibido. Puedes volver a Mi Ropero.</p></body></html>";
        var bytes = Encoding.UTF8.GetBytes(page);
        response.StatusCode = (int)HttpStatusCode.OK;
        response.ContentType = "text/html; charset=utf-8";
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, cancellationToken);
    }
}
