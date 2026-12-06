using System.Net;
using System.Net.Sockets;
using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

/// <summary>
/// Minimal HTTP CONNECT / SOCKS4 / SOCKS4a / SOCKS5 proxy used by the FTP proxy
/// integration tests. It forwards each accepted connection to the FTP test
/// server and then relays bytes in both directions.
/// </summary>
public sealed class FtpProxyTestServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoop;
    private readonly FtpProxyKind _kind;
    private readonly string? _expectedAuthorization;
    private int _connections;

    public int Port { get; }
    public int Connections => Volatile.Read(ref _connections);

    public FtpProxyTestServer(FtpProxyKind kind, string? username = null, string? password = null)
    {
        _kind = kind;
        if (!string.IsNullOrEmpty(username))
        {
            _expectedAuthorization = "Basic " + Convert.ToBase64String(
                Encoding.UTF8.GetBytes(username + ":" + (password ?? "")));
        }
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptLoop = AcceptLoopAsync();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }
            _ = Task.Run(() => HandleClientAsync(client, _cts.Token));
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            Interlocked.Increment(ref _connections);
            client.NoDelay = true;
            var stream = client.GetStream();
            TcpClient? upstream = null;
            try
            {
                switch (_kind)
                {
                    case FtpProxyKind.HttpConnect:
                        upstream = await HandleHttpConnectAsync(stream, ct);
                        break;
                    case FtpProxyKind.Socks4:
                    case FtpProxyKind.Socks4a:
                        upstream = await HandleSocks4Async(stream, _kind == FtpProxyKind.Socks4a, ct);
                        break;
                    case FtpProxyKind.Socks5:
                        upstream = await HandleSocks5Async(stream, ct);
                        break;
                }
                if (upstream is null) return;
                using (upstream)
                {
                    await RelayAsync(client, upstream, ct);
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
            {
                // A test connection may close while the assertion is finishing.
            }
        }
    }

    private async Task<TcpClient?> HandleHttpConnectAsync(NetworkStream stream, CancellationToken ct)
    {
        var headers = await ReadHeadersAsync(stream, ct);
        var lines = headers.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;
        var first = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (first.Length < 3 || first[0] != "CONNECT")
        {
            await WriteAsync(stream, "HTTP/1.1 400 Bad Request\r\nContent-Length: 0\r\n\r\n", ct);
            return null;
        }

        if (_expectedAuthorization is not null)
        {
            var authLine = lines.FirstOrDefault(line =>
                line.StartsWith("Proxy-Authorization:", StringComparison.OrdinalIgnoreCase));
            var authorization = authLine is null
                ? null
                : authLine["Proxy-Authorization:".Length..].Trim();
            if (!string.Equals(authorization, _expectedAuthorization, StringComparison.Ordinal))
            {
                await WriteAsync(stream,
                    "HTTP/1.1 407 Proxy Authentication Required\r\n" +
                    "Proxy-Authenticate: Basic realm=\"Gannet test\"\r\nContent-Length: 0\r\n\r\n", ct);
                return null;
            }
        }

        var (host, port) = ParseAuthority(first[1]);
        var upstream = await ConnectAsync(host, port, ct);
        await WriteAsync(stream, "HTTP/1.1 200 Connection Established\r\n\r\n", ct);
        return upstream;
    }

    private async Task<TcpClient?> HandleSocks5Async(NetworkStream stream, CancellationToken ct)
    {
        var greeting = new byte[2];
        if (!await ReadExactAsync(stream, greeting, ct) || greeting[0] != 0x05) return null;
        var methods = new byte[greeting[1]];
        if (!await ReadExactAsync(stream, methods, ct)) return null;
        if (!methods.Contains((byte)0x00))
        {
            await WriteAsync(stream, new byte[] { 0x05, 0xFF }, ct);
            return null;
        }
        await WriteAsync(stream, new byte[] { 0x05, 0x00 }, ct);

        var head = new byte[4];
        if (!await ReadExactAsync(stream, head, ct) || head[0] != 0x05 || head[1] != 0x01) return null;
        string host;
        switch (head[3])
        {
            case 0x01:
            {
                var address = new byte[4];
                if (!await ReadExactAsync(stream, address, ct)) return null;
                host = new IPAddress(address).ToString();
                break;
            }
            case 0x04:
            {
                var address = new byte[16];
                if (!await ReadExactAsync(stream, address, ct)) return null;
                host = new IPAddress(address).ToString();
                break;
            }
            case 0x03:
            {
                var length = new byte[1];
                if (!await ReadExactAsync(stream, length, ct)) return null;
                var name = new byte[length[0]];
                if (!await ReadExactAsync(stream, name, ct)) return null;
                host = Encoding.ASCII.GetString(name);
                break;
            }
            default:
                return null;
        }
        var portBytes = new byte[2];
        if (!await ReadExactAsync(stream, portBytes, ct)) return null;
        var port = (portBytes[0] << 8) | portBytes[1];

        var upstream = await ConnectAsync(host, port, ct);
        await WriteAsync(stream,
            new byte[] { 0x05, 0x00, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, ct);
        return upstream;
    }

    private async Task<TcpClient?> HandleSocks4Async(NetworkStream stream, bool allowHostName,
        CancellationToken ct)
    {
        var head = new byte[8];
        if (!await ReadExactAsync(stream, head, ct) || head[0] != 0x04 || head[1] != 0x01) return null;
        var port = (head[2] << 8) | head[3];
        var address = new IPAddress(head[4..8]);
        await ReadNullTerminatedAsync(stream, ct); // USERID

        var host = address.ToString();
        if (allowHostName && (address.Equals(IPAddress.Any) || address.Equals(IPAddress.Parse("0.0.0.1"))))
        {
            host = await ReadNullTerminatedAsync(stream, ct);
        }

        var upstream = await ConnectAsync(host, port, ct);
        await WriteAsync(stream, new byte[] { 0x00, 0x5A, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 }, ct);
        return upstream;
    }

    private static async Task<TcpClient> ConnectAsync(string host, int port, CancellationToken ct)
    {
        var client = new TcpClient { NoDelay = true };
        try
        {
            await client.ConnectAsync(host, port, ct);
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static async Task<string> ReadHeadersAsync(NetworkStream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var one = new byte[1];
        while (buffer.Length < 16 * 1024)
        {
            var read = await stream.ReadAsync(one.AsMemory(0, 1), ct);
            if (read == 0) throw new IOException("Proxy client closed the connection.");
            buffer.WriteByte(one[0]);
            if (buffer.Length >= 4)
            {
                var bytes = buffer.GetBuffer();
                var length = (int)buffer.Length;
                if (bytes[length - 4] == '\r' && bytes[length - 3] == '\n'
                    && bytes[length - 2] == '\r' && bytes[length - 1] == '\n')
                {
                    return Encoding.ASCII.GetString(bytes, 0, length);
                }
            }
        }
        throw new IOException("Proxy request headers are too large.");
    }

    private static async Task<string> ReadNullTerminatedAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new List<byte>(32);
        var one = new byte[1];
        while (buffer.Count < 1024)
        {
            var read = await stream.ReadAsync(one.AsMemory(0, 1), ct);
            if (read == 0) throw new IOException("Proxy client closed the connection.");
            if (one[0] == 0) return Encoding.ASCII.GetString(buffer.ToArray());
            buffer.Add(one[0]);
        }
        throw new IOException("Proxy field is too long.");
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, Memory<byte> buffer,
        CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..], ct);
            if (read == 0) return false;
            offset += read;
        }
        return true;
    }

    private static async Task WriteAsync(NetworkStream stream, string text, CancellationToken ct) =>
        await WriteAsync(stream, Encoding.ASCII.GetBytes(text), ct);

    private static async Task WriteAsync(NetworkStream stream, byte[] bytes, CancellationToken ct)
    {
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }

    private static async Task RelayAsync(TcpClient client, TcpClient upstream, CancellationToken ct)
    {
        var down = PumpAsync(client.GetStream(), upstream.GetStream(), ct);
        var up = PumpAsync(upstream.GetStream(), client.GetStream(), ct);
        await Task.WhenAny(down, up);
        try { client.Client.Shutdown(SocketShutdown.Both); } catch { }
        try { upstream.Client.Shutdown(SocketShutdown.Both); } catch { }
    }

    private static async Task PumpAsync(NetworkStream from, NetworkStream to, CancellationToken ct)
    {
        var buffer = new byte[32 * 1024];
        try
        {
            while (true)
            {
                var read = await from.ReadAsync(buffer, ct);
                if (read == 0) return;
                await to.WriteAsync(buffer.AsMemory(0, read), ct);
                await to.FlushAsync(ct);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException)
        {
        }
    }

    private static (string Host, int Port) ParseAuthority(string authority)
    {
        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']');
            if (close < 0) throw new IOException("Invalid proxy authority.");
            var host = authority[1..close];
            var rest = authority[(close + 1)..];
            if (!rest.StartsWith(':') || !int.TryParse(rest[1..], out var ipv6Port))
                throw new IOException("Invalid proxy authority.");
            return (host, ipv6Port);
        }

        var colon = authority.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(authority[(colon + 1)..], out var port))
            throw new IOException("Invalid proxy authority.");
        return (authority[..colon], port);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _listener.Stop(); } catch { }
        try { await _acceptLoop; } catch { }
        _cts.Dispose();
    }
}
