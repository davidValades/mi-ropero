using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Wardrobe.App;

public sealed record LoopbackPairingCallback(Guid DeviceId, string DeviceToken, DateTimeOffset ExpiresAtUtc, string State);

public sealed class LoopbackPairingListener : IDisposable
{
    private const int MaximumRequestBytes = 16 * 1024;
    private const string CallbackPath = "/mi-ropero-pairing/";
    private readonly string _allowedOrigin;
    private TcpListener? _listener;
    private string? _expectedState;

    public LoopbackPairingListener(string allowedOrigin = "https://mi-ropero.vercel.app")
    {
        if (!Uri.TryCreate(allowedOrigin, UriKind.Absolute, out var origin) ||
            origin.Scheme != Uri.UriSchemeHttps || origin.AbsolutePath != "/" ||
            !string.IsNullOrEmpty(origin.Query) || !string.IsNullOrEmpty(origin.Fragment))
            throw new ArgumentException("El origen de emparejamiento debe ser HTTPS.", nameof(allowedOrigin));

        _allowedOrigin = origin.GetLeftPart(UriPartial.Authority);
    }

    public Uri CreateLoopbackUri(string state)
    {
        if (string.IsNullOrWhiteSpace(state)) throw new ArgumentException("El estado de emparejamiento es obligatorio.", nameof(state));
        if (_listener is not null) throw new InvalidOperationException("El receptor local ya está activo.");

        _expectedState = state;
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start(1);
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        return new Uri($"http://127.0.0.1:{port}{CallbackPath}");
    }

    public async Task<LoopbackPairingCallback> WaitForCompletionAsync(CancellationToken cancellationToken)
    {
        var listener = _listener ?? throw new InvalidOperationException("El receptor local todavía no está activo.");
        using var client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var request = await ReadRequestAsync(client.GetStream(), cancellationToken).ConfigureAwait(false);
            if (request.Method != "POST" || request.Path != CallbackPath ||
                !string.Equals(request.Origin, _allowedOrigin, StringComparison.Ordinal) ||
                !request.ContentType.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
            {
                await WriteResponseAsync(client.GetStream(), HttpStatusCode.BadRequest, cancellationToken).ConfigureAwait(false);
                throw new UnauthorizedAccessException("La respuesta de emparejamiento no procede del flujo autorizado.");
            }

            var fields = ParseForm(request.Body);
            var deviceId = fields.GetValueOrDefault("deviceId");
            var deviceToken = fields.GetValueOrDefault("deviceToken");
            var expiresAtUtc = fields.GetValueOrDefault("expiresAtUtc");
            var state = fields.GetValueOrDefault("state");
            if (!Guid.TryParse(deviceId, out var parsedDeviceId) || parsedDeviceId == Guid.Empty ||
                string.IsNullOrWhiteSpace(deviceToken) || deviceToken.Length > 4096 ||
                !DateTimeOffset.TryParse(expiresAtUtc, out var parsedExpiry) || parsedExpiry <= DateTimeOffset.UtcNow ||
                string.IsNullOrWhiteSpace(state) || !FixedTimeEquals(_expectedState!, state))
            {
                await WriteResponseAsync(client.GetStream(), HttpStatusCode.BadRequest, cancellationToken).ConfigureAwait(false);
                throw new UnauthorizedAccessException("La respuesta de emparejamiento no contiene los datos esperados.");
            }

            await WriteResponseAsync(client.GetStream(), HttpStatusCode.OK, cancellationToken).ConfigureAwait(false);
            return new LoopbackPairingCallback(parsedDeviceId, deviceToken, parsedExpiry, state);
        }
        finally
        {
            listener.Stop();
            _listener = null;
            _expectedState = null;
        }
    }

    public void Dispose()
    {
        _listener?.Stop();
        _listener = null;
        _expectedState = null;
    }

    private static async Task<HttpRequest> ReadRequestAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        using var headerBytes = new MemoryStream();
        uint tail = 0;
        while (headerBytes.Length < 8192)
        {
            var one = new byte[1];
            var read = await stream.ReadAsync(one, cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new IOException("La conexión local se cerró antes de completar la solicitud.");
            headerBytes.WriteByte(one[0]);
            tail = (tail << 8) | one[0];
            if (tail == 0x0D0A0D0Au) break;
        }

        if (tail != 0x0D0A0D0Au) throw new IOException("Las cabeceras de emparejamiento son demasiado largas.");
        var headerText = Encoding.ASCII.GetString(headerBytes.ToArray());
        var lines = headerText.Split("\r\n", StringSplitOptions.None);
        var requestLine = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestLine.Length != 3 || requestLine[2] != "HTTP/1.1")
            throw new IOException("La solicitud local de emparejamiento no es válida.");

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':');
            if (separator > 0) headers[line[..separator].Trim()] = line[(separator + 1)..].Trim();
        }

        if (!int.TryParse(headers.GetValueOrDefault("Content-Length"), out var contentLength) ||
            contentLength is < 1 or > MaximumRequestBytes)
            throw new IOException("El contenido del emparejamiento tiene un tamaño no permitido.");

        var body = new byte[contentLength];
        await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return new HttpRequest(
            requestLine[0],
            requestLine[1],
            headers.GetValueOrDefault("Origin") ?? string.Empty,
            headers.GetValueOrDefault("Content-Type") ?? string.Empty,
            Encoding.UTF8.GetString(body));
    }

    private static Dictionary<string, string> ParseForm(string body)
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = Decode(separator < 0 ? pair : pair[..separator]);
            var value = Decode(separator < 0 ? string.Empty : pair[(separator + 1)..]);
            if (!fields.TryAdd(key, value)) throw new UnauthorizedAccessException("La respuesta de emparejamiento contiene campos repetidos.");
        }
        return fields;
    }

    private static string Decode(string value) => Uri.UnescapeDataString(value.Replace('+', ' '));

    private static bool FixedTimeEquals(string expected, string actual)
    {
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(actual);
        return expectedBytes.Length == actualBytes.Length && CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private static async Task WriteResponseAsync(NetworkStream stream, HttpStatusCode status, CancellationToken cancellationToken)
    {
        var message = status == HttpStatusCode.OK
            ? "Autorización recibida. Puedes volver a Mi Ropero."
            : "No se pudo validar el emparejamiento. Vuelve a la aplicación.";
        var body = Encoding.UTF8.GetBytes($"<!doctype html><html lang=\"es\"><meta charset=\"utf-8\"><meta name=\"referrer\" content=\"no-referrer\"><title>Mi Ropero</title><body><p>{message}</p></body></html>");
        var header = Encoding.ASCII.GetBytes($"HTTP/1.1 {(int)status} {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(header, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
    }

    private sealed record HttpRequest(string Method, string Path, string Origin, string ContentType, string Body);
}
