using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Gannet.Core.Tests;

/// <summary>
/// Small raw HTTP/1.1 server for Grabber tests. It binds every IPv4 interface
/// so tests can present two distinct host names (127.0.0.1 and 127.0.0.2)
/// without DNS. Routes are matched by path and query, then by path.
/// </summary>
public sealed class GrabberTestServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly Dictionary<string, GrabberRoute> _routes = new(StringComparer.OrdinalIgnoreCase);
    private int _requestCount;

    public int Port { get; }
    public string BaseUrl => $"http://127.0.0.1:{Port}";
    public string AltBaseUrl => $"http://127.0.0.2:{Port}";
    public int RequestCount => Volatile.Read(ref _requestCount);

    public GrabberTestServer()
    {
        _listener = new TcpListener(IPAddress.Any, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = Task.Run(AcceptLoopAsync);
    }

    public void Html(string path, string html)
        => Raw(path, 200, Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8");

    public void Body(string path, string text, string contentType)
        => Raw(path, 200, Encoding.UTF8.GetBytes(text), contentType);

    public void File(string path, byte[] body, string contentType,
        bool head = true, bool range = true, string? disposition = null)
        => Raw(path, 200, body, contentType, head, range, disposition);

    public void Redirect(string path, string location, int status = 302)
    {
        lock (_routes)
        {
            _routes[path] = new GrabberRoute
            {
                Status = status,
                Location = location,
                ContentType = "text/plain",
                Body = []
            };
        }
    }

    public void Robots(string text)
        => Raw("/robots.txt", 200, Encoding.UTF8.GetBytes(text), "text/plain");

    public void Raw(string path, int status, byte[] body, string contentType,
        bool head = true, bool range = true, string? disposition = null)
    {
        lock (_routes)
        {
            _routes[path] = new GrabberRoute
            {
                Status = status,
                Body = body,
                ContentType = contentType,
                AllowHead = head,
                AllowRange = range,
                Disposition = disposition,
                ETag = "\"v1\""
            };
        }
    }

    public static string Page(string title, string body) =>
        $"<!doctype html><html><head><title>{title}</title></head><body>{body}</body></html>";

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
            _ = Task.Run(() => HandleAsync(client));
        }
    }

    private async Task HandleAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII,
                    detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
                var requestLine = await reader.ReadLineAsync(_cts.Token);
                if (string.IsNullOrWhiteSpace(requestLine)) return;

                var parts = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2) return;
                var method = parts[0];
                var target = parts[1];

                var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string? line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync(_cts.Token)))
                {
                    var colon = line.IndexOf(':');
                    if (colon > 0)
                    {
                        headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                    }
                }

                Interlocked.Increment(ref _requestCount);
                var route = FindRoute(target);
                var bytes = BuildResponse(method, route, headers);
                await stream.WriteAsync(bytes, _cts.Token);
                await stream.FlushAsync(_cts.Token);
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
            catch (SocketException)
            {
            }
        }
    }

    private GrabberRoute? FindRoute(string target)
    {
        lock (_routes)
        {
            if (_routes.TryGetValue(target, out var exact)) return exact;
            var query = target.IndexOf('?');
            var path = query >= 0 ? target[..query] : target;
            return _routes.TryGetValue(path, out var route) ? route : null;
        }
    }

    private static byte[] BuildResponse(string method, GrabberRoute? route,
        IReadOnlyDictionary<string, string> headers)
    {
        var isHead = method.Equals("HEAD", StringComparison.OrdinalIgnoreCase);
        var status = route?.Status ?? 404;
        var reason = status switch
        {
            200 => "OK",
            206 => "Partial Content",
            301 => "Moved Permanently",
            302 => "Found",
            403 => "Forbidden",
            404 => "Not Found",
            405 => "Method Not Allowed",
            500 => "Internal Server Error",
            _ => "Status"
        };
        var body = route?.Body ?? Encoding.UTF8.GetBytes("not found");
        var contentType = route?.ContentType ?? "text/plain";

        if (isHead && route is { AllowHead: false })
        {
            status = 405;
            reason = "Method Not Allowed";
            body = [];
            contentType = "text/plain";
        }

        var range = headers.GetValueOrDefault("Range");
        var partial = !isHead
            && range is not null
            && route is { AllowRange: true }
            && body.Length > 0;
        if (partial)
        {
            var requested = range!.Replace("bytes=", "").Split('-');
            var start = int.TryParse(requested[0], out var parsed) ? parsed : 0;
            var end = requested.Length > 1 && int.TryParse(requested[1], out var parsedEnd)
                ? Math.Min(parsedEnd, body.Length - 1)
                : body.Length - 1;
            if (start <= end)
            {
                body = body[start..(end + 1)];
                status = 206;
                reason = "Partial Content";
            }
        }

        var builder = new StringBuilder();
        builder.Append($"HTTP/1.1 {status} {reason}\r\n");
        builder.Append("Connection: close\r\n");
        builder.Append($"Date: {DateTimeOffset.UtcNow:R}\r\n");
        if (route?.Location is { } location) builder.Append($"Location: {location}\r\n");
        if (route?.ETag is { } etag) builder.Append($"ETag: {etag}\r\n");
        if (route?.LastModified is { } modified)
        {
            builder.Append($"Last-Modified: {modified:R}\r\n");
        }
        if (route?.Disposition is { } disposition)
        {
            builder.Append($"Content-Disposition: {disposition}\r\n");
        }

        if (partial && status == 206)
        {
            var total = route!.Body.Length;
            builder.Append($"Content-Range: bytes 0-0/{total}\r\n");
        }
        builder.Append($"Content-Type: {contentType}\r\n");
        builder.Append($"Content-Length: {body.Length}\r\n");
        builder.Append("\r\n");

        var head = Encoding.ASCII.GetBytes(builder.ToString());
        if (isHead || status == 304) return head;
        var result = new byte[head.Length + body.Length];
        Buffer.BlockCopy(head, 0, result, 0, head.Length);
        Buffer.BlockCopy(body, 0, result, head.Length, body.Length);
        return result;
    }

    public void Dispose()
    {
        _cts.Cancel();
        _listener.Stop();
        try
        {
            _acceptLoop.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        _cts.Dispose();
    }

    private sealed class GrabberRoute
    {
        public int Status { get; set; } = 200;
        public byte[] Body { get; set; } = [];
        public string ContentType { get; set; } = "text/plain";
        public bool AllowHead { get; set; } = true;
        public bool AllowRange { get; set; } = true;
        public string? Location { get; set; }
        public string? Disposition { get; set; }
        public string? ETag { get; set; }
        public DateTimeOffset? LastModified { get; set; }
    }
}
