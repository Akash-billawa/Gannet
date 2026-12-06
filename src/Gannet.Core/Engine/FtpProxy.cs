using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Gannet.Core.Engine;

/// <summary>The proxy protocols Gannet can use for its raw FTP connections.</summary>
public enum FtpProxyKind
{
    HttpConnect,
    Socks4,
    Socks4a,
    Socks5
}

/// <summary>
/// The endpoint and credentials for one FTP proxy. This is deliberately
/// independent of the Shell's persisted ProxyProfile so the Core FTP client
/// stays UI-neutral.
/// </summary>
public sealed record FtpProxySettings(
    FtpProxyKind Kind,
    string Host,
    int Port,
    string? Username = null,
    string? Password = null);

/// <summary>
/// Establishes a TCP tunnel through an HTTP CONNECT or SOCKS proxy. FTP needs a
/// tunnel rather than an HTTP proxy request because it uses a separate control
/// connection and one data connection per transfer.
/// </summary>
internal static class FtpProxyConnector
{
    private const int MaxHttpHeaderBytes = 16 * 1024;

    public static async Task<TcpClient> ConnectAsync(string host, int port,
        FtpProxySettings? proxy, CancellationToken ct)
    {
        ValidateTarget(host, port);
        var client = new TcpClient { NoDelay = true };
        try
        {
            if (proxy is null)
            {
                await client.ConnectAsync(NormalizeHost(host), port, ct).ConfigureAwait(false);
                return client;
            }

            ValidateProxy(proxy);
            await client.ConnectAsync(proxy.Host.Trim(), proxy.Port, ct).ConfigureAwait(false);
            var stream = client.GetStream();
            switch (proxy.Kind)
            {
                case FtpProxyKind.HttpConnect:
                    await HttpConnectAsync(stream, host, port, proxy, ct).ConfigureAwait(false);
                    break;
                case FtpProxyKind.Socks4:
                case FtpProxyKind.Socks4a:
                    await Socks4Async(stream, host, port, proxy, ct).ConfigureAwait(false);
                    break;
                case FtpProxyKind.Socks5:
                    await Socks5Async(stream, host, port, proxy, ct).ConfigureAwait(false);
                    break;
                default:
                    throw new FtpProtocolException("Unsupported FTP proxy type.");
            }
            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private static void ValidateTarget(string host, int port)
    {
        if (string.IsNullOrWhiteSpace(host))
            throw new FtpProtocolException("FTP proxy target host is empty.");
        if (port is <= 0 or > 65535)
            throw new FtpProtocolException("FTP proxy target port is invalid.");
    }

    private static void ValidateProxy(FtpProxySettings proxy)
    {
        if (string.IsNullOrWhiteSpace(proxy.Host))
            throw new FtpProtocolException("FTP proxy address is empty.");
        if (proxy.Port is <= 0 or > 65535)
            throw new FtpProtocolException("FTP proxy port is invalid.");
    }

    private static async Task HttpConnectAsync(NetworkStream stream,
        string host, int port, FtpProxySettings proxy, CancellationToken ct)
    {
        var authority = Authority(host, port);
        var request = new StringBuilder(160)
            .Append("CONNECT ").Append(authority).Append(" HTTP/1.1\r\n")
            .Append("Host: ").Append(authority).Append("\r\n")
            .Append("Proxy-Connection: Keep-Alive\r\n");
        if (!string.IsNullOrEmpty(proxy.Username))
        {
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes(
                proxy.Username + ":" + (proxy.Password ?? "")));
            request.Append("Proxy-Authorization: Basic ").Append(credentials).Append("\r\n");
        }
        request.Append("\r\n");

        var payload = Encoding.ASCII.GetBytes(request.ToString());
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        var response = await ReadHttpHeadersAsync(stream, ct).ConfigureAwait(false);
        var statusLine = response.Split("\r\n", 2, StringSplitOptions.None)[0];
        var parts = statusLine.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[1] != "200")
            throw new FtpProtocolException($"FTP proxy refused CONNECT ({statusLine}).");
    }

    private static async Task<string> ReadHttpHeadersAsync(NetworkStream stream, CancellationToken ct)
    {
        // Read one byte at a time so the proxy's response cannot consume the
        // FTP greeting that arrives immediately behind the tunnel.
        using var headers = new MemoryStream();
        var one = new byte[1];
        while (headers.Length < MaxHttpHeaderBytes)
        {
            var read = await stream.ReadAsync(one.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (read == 0)
                throw new FtpProtocolException("FTP proxy closed the connection during CONNECT.");
            headers.WriteByte(one[0]);
            if (headers.Length >= 4)
            {
                var bytes = headers.GetBuffer();
                var length = (int)headers.Length;
                if (bytes[length - 4] == '\r' && bytes[length - 3] == '\n'
                    && bytes[length - 2] == '\r' && bytes[length - 1] == '\n')
                {
                    return Encoding.ASCII.GetString(bytes, 0, length);
                }
            }
        }
        throw new FtpProtocolException("FTP proxy sent an oversized CONNECT response.");
    }

    private static async Task Socks5Async(NetworkStream stream,
        string host, int port, FtpProxySettings proxy, CancellationToken ct)
    {
        var hasCredentials = !string.IsNullOrEmpty(proxy.Username);
        var methods = hasCredentials
            ? new byte[] { 0x00, 0x02 }
            : new byte[] { 0x00 };
        var greeting = new byte[2 + methods.Length];
        greeting[0] = 0x05;
        greeting[1] = (byte)methods.Length;
        methods.CopyTo(greeting, 2);
        await stream.WriteAsync(greeting, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        var selected = new byte[2];
        await ReadExactAsync(stream, selected, ct).ConfigureAwait(false);
        if (selected[0] != 0x05)
            throw new FtpProtocolException("FTP proxy returned an invalid SOCKS5 greeting.");
        if (selected[1] == 0x02)
        {
            await Socks5AuthenticateAsync(stream, proxy, ct).ConfigureAwait(false);
        }
        else if (selected[1] != 0x00)
        {
            throw new FtpProtocolException("FTP proxy did not accept a supported SOCKS5 authentication method.");
        }

        var request = BuildSocks5Request(host, port);
        await stream.WriteAsync(request, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);

        var reply = new byte[4];
        await ReadExactAsync(stream, reply, ct).ConfigureAwait(false);
        if (reply[0] != 0x05)
            throw new FtpProtocolException("FTP proxy returned an invalid SOCKS5 reply.");
        if (reply[1] != 0x00)
            throw new FtpProtocolException($"SOCKS5 proxy refused the FTP connection (code {reply[1]}).");

        var addressLength = reply[3] switch
        {
            0x01 => 4,
            0x04 => 16,
            0x03 => await ReadSocks5DomainLengthAsync(stream, ct).ConfigureAwait(false),
            _ => throw new FtpProtocolException("SOCKS5 proxy returned an invalid address type.")
        };
        var discard = new byte[addressLength + 2];
        await ReadExactAsync(stream, discard, ct).ConfigureAwait(false);
    }

    private static async Task Socks5AuthenticateAsync(NetworkStream stream,
        FtpProxySettings proxy, CancellationToken ct)
    {
        var user = Encoding.UTF8.GetBytes(proxy.Username ?? "");
        var password = Encoding.UTF8.GetBytes(proxy.Password ?? "");
        if (user.Length > 255 || password.Length > 255)
            throw new FtpProtocolException("SOCKS5 proxy credentials are too long.");

        var request = new byte[3 + user.Length + password.Length];
        request[0] = 0x01;
        request[1] = (byte)user.Length;
        user.CopyTo(request, 2);
        request[2 + user.Length] = (byte)password.Length;
        password.CopyTo(request, 3 + user.Length);

        await stream.WriteAsync(request, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
        var reply = new byte[2];
        await ReadExactAsync(stream, reply, ct).ConfigureAwait(false);
        if (reply[1] != 0x00)
            throw new FtpProtocolException("SOCKS5 proxy rejected the supplied credentials.");
    }

    private static async Task<int> ReadSocks5DomainLengthAsync(NetworkStream stream, CancellationToken ct)
    {
        var length = new byte[1];
        await ReadExactAsync(stream, length, ct).ConfigureAwait(false);
        return length[0];
    }

    private static byte[] BuildSocks5Request(string host, int port)
    {
        var normalized = NormalizeHost(host);
        byte[] address;
        byte addressType;
        if (IPAddress.TryParse(normalized, out var ip))
        {
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                addressType = 0x01;
                address = ip.GetAddressBytes();
            }
            else if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                addressType = 0x04;
                address = ip.GetAddressBytes();
            }
            else
            {
                throw new FtpProtocolException("SOCKS5 proxy does not support the FTP host address family.");
            }
        }
        else
        {
            addressType = 0x03;
            address = Encoding.ASCII.GetBytes(ToIdn(normalized));
            if (address.Length is 0 or > 255)
                throw new FtpProtocolException("FTP proxy host name is too long.");
        }

        var request = new byte[4 + (addressType == 0x03 ? 1 : 0) + address.Length + 2];
        request[0] = 0x05;
        request[1] = 0x01;
        request[2] = 0x00;
        request[3] = addressType;
        var offset = 4;
        if (addressType == 0x03) request[offset++] = (byte)address.Length;
        address.CopyTo(request, offset);
        offset += address.Length;
        request[offset] = (byte)(port >> 8);
        request[offset + 1] = (byte)(port & 0xFF);
        return request;
    }

    private static async Task Socks4Async(NetworkStream stream,
        string host, int port, FtpProxySettings proxy, CancellationToken ct)
    {
        var normalized = NormalizeHost(host);
        var isSocks4a = proxy.Kind == FtpProxyKind.Socks4a;
        var isIp = IPAddress.TryParse(normalized, out var parsedAddress);
        IPAddress target;
        byte[]? hostName = null;

        if (isIp && parsedAddress!.AddressFamily == AddressFamily.InterNetwork)
        {
            target = parsedAddress;
        }
        else if (isSocks4a)
        {
            if (isIp)
                throw new FtpProtocolException("SOCKS4a cannot reach an IPv6-only FTP host.");
            target = IPAddress.Parse("0.0.0.1");
            hostName = Encoding.ASCII.GetBytes(ToIdn(normalized));
            if (hostName.Length > 255)
                throw new FtpProtocolException("FTP proxy host name is too long for SOCKS4a.");
        }
        else
        {
            var addresses = await Dns.GetHostAddressesAsync(normalized, ct).ConfigureAwait(false);
            target = addresses.FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork)
                ?? throw new FtpProtocolException("SOCKS4 proxy cannot reach an IPv6-only FTP host.");
        }

        var user = Encoding.ASCII.GetBytes(proxy.Username ?? "");
        var request = new List<byte>(9 + user.Length + (hostName?.Length ?? 0))
        {
            0x04,
            0x01,
            (byte)(port >> 8),
            (byte)(port & 0xFF)
        };
        request.AddRange(target.GetAddressBytes());
        request.AddRange(user);
        request.Add(0x00);
        if (hostName is not null)
        {
            request.AddRange(hostName);
            request.Add(0x00);
        }

        await stream.WriteAsync(request.ToArray(), ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
        var reply = new byte[8];
        await ReadExactAsync(stream, reply, ct).ConfigureAwait(false);
        if (reply[1] != 0x5A)
            throw new FtpProtocolException($"SOCKS4 proxy refused the FTP connection (code {reply[1]}).");
    }

    private static async Task ReadExactAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[offset..], ct).ConfigureAwait(false);
            if (read == 0)
                throw new FtpProtocolException("FTP proxy closed the connection during negotiation.");
            offset += read;
        }
    }

    private static string Authority(string host, int port)
    {
        var normalized = ToIdn(NormalizeHost(host));
        return normalized.Contains(':', StringComparison.Ordinal)
            ? $"[{normalized}]:{port}"
            : $"{normalized}:{port}";
    }

    private static string NormalizeHost(string host) => host.Trim().Trim('[', ']');

    private static string ToIdn(string host)
    {
        try
        {
            return new IdnMapping().GetAscii(host);
        }
        catch (ArgumentException)
        {
            return host;
        }
    }
}
