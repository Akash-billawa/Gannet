using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Gannet.Core.Tests.Soak;

/// <summary>
/// In-process loopback chaos server (no internet, ephemeral ports). Exercises
/// 429 storms, mid-stream RSTs, read stalls, cross-origin redirects and ETag
/// rotations while capturing every request header for leak/leakage assertions.
/// </summary>
public sealed class ChaosInjector : IDisposable
{
    private readonly TcpListener _primary;
    private readonly TcpListener _redirect;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _primaryLoop;
    private readonly Task _redirectLoop;
    private long _etag;

    public byte[] Payload { get; }
    public Uri Url { get; }
    public Uri RedirectUrl { get; }
    public Uri SameHostRedirectUrl { get; }
    public ConcurrentQueue<string> PrimaryHeaders { get; } = new();
    public ConcurrentQueue<string> RedirectHeaders { get; } = new();
    public int ThrottleCount;
    public int ResetCount;
    public int StallCount;
    public int RedirectCount;
    public int EtagRotations;

    public ChaosInjector(byte[]? payload = null)
    {
        Payload = payload ?? Enumerable.Range(0, 64 * 1024).Select(i => (byte)(i % 251)).ToArray();
        _primary = new TcpListener(IPAddress.Loopback, 0);
        _redirect = new TcpListener(IPAddress.Loopback, 0);
        _primary.Start();
        _redirect.Start();
        var primaryPort = ((IPEndPoint)_primary.LocalEndpoint).Port;
        var redirectPort = ((IPEndPoint)_redirect.LocalEndpoint).Port;
        Url = new Uri($"http://127.0.0.1:{primaryPort}/ok");
        // Different hostname (not just a different port) so the CookieContainer
        // genuinely treats the redirect target as cross-origin.
        RedirectUrl = new Uri($"http://localhost:{redirectPort}/ok");
        SameHostRedirectUrl = new Uri($"http://127.0.0.1:{redirectPort}/ok");
        _primaryLoop = Task.Run(() => AcceptLoopAsync(_primary, true));
        _redirectLoop = Task.Run(() => AcceptLoopAsync(_redirect, false));
    }

    private async Task AcceptLoopAsync(TcpListener listener, bool primary)
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try { client = await listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false); }
            catch { return; }
            _ = Task.Run(() => HandleAsync(client, primary));
        }
    }

    private async Task HandleAsync(TcpClient client, bool primary)
    {
        using (client)
        {
            var stream = client.GetStream();
            var request = await ReadRequestAsync(stream).ConfigureAwait(false);
            if (request is null) return;
            (primary ? PrimaryHeaders : RedirectHeaders).Enqueue(request);
            var requestLine = request.Split('\n')[0];
            var path = requestLine.Split(' ').ElementAtOrDefault(1) ?? "/ok";
            // HEAD probing of the redirect endpoint must report the real payload
            // length; a 302 with Content-Length 0 would make the engine think the
            // file is empty and finalize a zero-byte part.
            if (path == "/redirect-samehost" && requestLine.StartsWith("HEAD ", StringComparison.Ordinal))
            {
                await SendAsync(stream, 200, "Accept-Ranges: bytes\r\n", Payload).ConfigureAwait(false);
                return;
            }

            switch (path)
            {
                case "/429":
                    Interlocked.Increment(ref ThrottleCount);
                    await SendAsync(stream, 429, "Retry-After: 0\r\n", Encoding.ASCII.GetBytes("throttled")).ConfigureAwait(false);
                    return;
                case "/reset":
                    Interlocked.Increment(ref ResetCount);
                    await SendHeadersAsync(stream, 200, $"Content-Length: {Payload.Length}\r\nETag: \"chaos\"\r\n").ConfigureAwait(false);
                    await stream.WriteAsync(Payload.AsMemory(0, Payload.Length / 2)).ConfigureAwait(false);
                    await stream.FlushAsync().ConfigureAwait(false);
                    client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Linger, new LingerOption(true, 0));
                    return;
                case "/stall":
                    Interlocked.Increment(ref StallCount);
                    await SendHeadersAsync(stream, 200, $"Content-Length: {Payload.Length}\r\n").ConfigureAwait(false);
                    await stream.WriteAsync(Payload.AsMemory(0, 64)).ConfigureAwait(false);
                    await Task.Delay(1200).ConfigureAwait(false);
                    return;
                case "/redirect":
                    Interlocked.Increment(ref RedirectCount);
                    await SendAsync(stream, 302, $"Location: {RedirectUrl}\r\n", Array.Empty<byte>()).ConfigureAwait(false);
                    return;
                case "/redirect-samehost":
                    Interlocked.Increment(ref RedirectCount);
                    await SendAsync(stream, 302, $"Location: {SameHostRedirectUrl}\r\n", Array.Empty<byte>()).ConfigureAwait(false);
                    return;
                case "/etag":
                    Interlocked.Increment(ref EtagRotations);
                    var tag = Interlocked.Increment(ref _etag);
                    await SendAsync(stream, 200, $"ETag: \"v{tag}\"\r\n", Payload).ConfigureAwait(false);
                    return;
                default:
                    await SendAsync(stream, 200, $"ETag: \"ok\"\r\n", Payload).ConfigureAwait(false);
                    return;
            }
        }
    }

    private static async Task<string?> ReadRequestAsync(NetworkStream stream)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (bytes.Count < 16 * 1024)
        {
            var read = await stream.ReadAsync(one).ConfigureAwait(false);
            if (read == 0) return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray());
            bytes.Add(one[0]);
            var count = bytes.Count;
            if (count >= 4 && bytes[count - 4] == '\r' && bytes[count - 3] == '\n'
                && bytes[count - 2] == '\r' && bytes[count - 1] == '\n') break;
        }
        return Encoding.ASCII.GetString(bytes.ToArray());
    }

    private static Task SendHeadersAsync(NetworkStream stream, int status, string extra)
        => SendAsync(stream, status, extra, Array.Empty<byte>(), keepOpen: true);

    private static async Task SendAsync(NetworkStream stream, int status, string extra, byte[] body,
        bool keepOpen = false)
    {
        var header = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {status} {(status == 200 ? "OK" : status == 302 ? "Found" : "Throttled")}\r\n" +
            $"Content-Length: {body.Length}\r\nAccept-Ranges: bytes\r\n" + extra + "Connection: close\r\n\r\n");
        await stream.WriteAsync(header).ConfigureAwait(false);
        if (body.Length > 0) await stream.WriteAsync(body).ConfigureAwait(false);
        await stream.FlushAsync().ConfigureAwait(false);
        if (!keepOpen) stream.Close();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _primary.Stop();
        _redirect.Stop();
        try { _primaryLoop.Wait(TimeSpan.FromSeconds(2)); } catch { }
        try { _redirectLoop.Wait(TimeSpan.FromSeconds(2)); } catch { }
    }
}
