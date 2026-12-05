using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Security;

namespace Gannet.Core.Networking;

public enum ProxyMode { System, None, Http, Https, Socks5, Socks5h }

public sealed record ProxyProfile(
    Guid Id,
    string Name,
    ProxyMode Mode,
    string? Host,
    int Port,
    CredentialRef? CredentialRef,
    IReadOnlyList<string> BypassList);

/// <summary>
/// WP-2.2 proxy wiring with true SOCKS5h (REQ-ENG-012, FEAT-014). In Socks5h
/// mode the target hostname is sent as ATYP=0x03; no local DNS lookup occurs.
/// </summary>
public sealed class ProxyFactory
{
    private readonly ICredentialVault _vault;
    private readonly UrlGuard _urlGuard;
    private readonly NetworkTimeoutPolicy _timeouts;

    public ProxyFactory(ICredentialVault vault, UrlGuard urlGuard, NetworkTimeoutPolicy? timeouts = null)
    {
        _vault = vault;
        _urlGuard = urlGuard;
        _timeouts = timeouts ?? NetworkTimeoutPolicy.Default;
    }

    public void Configure(SocketsHttpHandler handler, ProxyProfile? profile)
    {
        if (profile is null || profile.Mode == ProxyMode.None)
        {
            handler.UseProxy = false;
            handler.Proxy = null;
            return;
        }
        if (profile.Mode == ProxyMode.System)
        {
            handler.UseProxy = true;
            handler.Proxy = HttpClient.DefaultProxy;
            return;
        }
        if (profile.Mode is ProxyMode.Http or ProxyMode.Https)
        {
            var uri = new Uri($"{(profile.Mode == ProxyMode.Https ? "https" : "http")}://{profile.Host}:{profile.Port}/");
            var proxy = new WebProxy(uri, true, profile.BypassList.ToArray());
            if (profile.CredentialRef.HasValue)
            {
                var cred = _vault.GetMetadataAsync(profile.CredentialRef.Value).GetAwaiter().GetResult();
                if (cred is not null)
                {
                    var secret = _vault.UseSecretAsync(profile.CredentialRef.Value, (m, s) => Encoding.UTF8.GetString(s))
                        .GetAwaiter().GetResult();
                    if (secret.Found) proxy.Credentials = new NetworkCredential(cred.Username, secret.Result);
                }
            }
            handler.UseProxy = true;
            handler.Proxy = proxy;
            return;
        }
        handler.UseProxy = false;
        handler.Proxy = null;
        if (profile.Mode is ProxyMode.Socks5 or ProxyMode.Socks5h)
            handler.ConnectCallback = (ctx, ct) => ConnectSocksAsync(profile, ctx.DnsEndPoint, ct);
    }

    public static bool IsBypassed(ProxyProfile profile, string host)
    {
        foreach (var entry in profile.BypassList)
        {
            if (entry.Equals("<local>", StringComparison.OrdinalIgnoreCase)
                && (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host == "127.0.0.1")) return true;
            if (entry.StartsWith("*.", StringComparison.Ordinal)
                && host.EndsWith(entry[1..], StringComparison.OrdinalIgnoreCase)) return true;
            if (entry.Equals(host, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private async ValueTask<Stream> ConnectSocksAsync(ProxyProfile profile, DnsEndPoint target, CancellationToken ct)
    {
        if (IsBypassed(profile, target.Host))
            throw new InvalidOperationException("BYPASS_PROXY"); // caller falls through to direct SSRF-guarded callback

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeouts.ConnectTimeout);
        var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(profile.Host!, profile.Port, cts.Token).ConfigureAwait(false);
            var greeting = new List<byte> { 0x05, 0x02, 0x00, 0x02 };
            var useAuth = profile.CredentialRef.HasValue;
            if (!useAuth) { greeting[1] = 0x01; greeting.RemoveRange(2, 2); }
            await SendAllAsync(socket, greeting.ToArray(), cts.Token).ConfigureAwait(false);
            var methodReply = await ReadExactAsync(socket, 2, cts.Token).ConfigureAwait(false);
            if (methodReply[0] != 0x05 || methodReply[1] == 0xFF)
                throw new IOException("SOCKS5 authentication method rejected.");

            if (useAuth && methodReply[1] == 0x02)
            {
                var meta = await _vault.GetMetadataAsync(profile.CredentialRef!.Value, cts.Token).ConfigureAwait(false);
                var secret = await _vault.UseSecretAsync(profile.CredentialRef!.Value, (m, s) => s.ToArray(), cts.Token).ConfigureAwait(false);
                if (meta is null || !secret.Found) throw new IOException("SOCKS5 credentials unavailable.");
                try
                {
                    var user = Encoding.UTF8.GetBytes(meta.Username);
                    var pass = secret.Result!;
                    var auth = new byte[3 + user.Length + pass.Length];
                    auth[0] = 0x01; auth[1] = (byte)user.Length;
                    user.CopyTo(auth, 2); auth[2 + user.Length] = (byte)pass.Length;
                    pass.CopyTo(auth, 3 + user.Length);
                    await SendAllAsync(socket, auth, cts.Token).ConfigureAwait(false);
                    var authReply = await ReadExactAsync(socket, 2, cts.Token).ConfigureAwait(false);
                    if (authReply[1] != 0x00) throw new IOException("SOCKS5 username/password authentication failed.");
                }
                finally { CryptographicOperations.ZeroMemory(secret.Result!); }
            }

            var request = BuildConnectRequest(profile.Mode, target);
            await SendAllAsync(socket, request, cts.Token).ConfigureAwait(false);
            var replyHead = await ReadExactAsync(socket, 4, cts.Token).ConfigureAwait(false);
            if (replyHead[1] != 0x00) throw new IOException($"SOCKS5 connect failed (REP={replyHead[1]}).");
            var addressLength = replyHead[3] switch { 0x01 => 4, 0x04 => 16, 0x03 => (await ReadExactAsync(socket, 1, cts.Token))[0], _ => throw new IOException("Malformed SOCKS5 reply.") };
            await ReadExactAsync(socket, addressLength + 2, cts.Token).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static byte[] BuildConnectRequest(ProxyMode mode, DnsEndPoint target)
    {
        var hostBytes = Encoding.ASCII.GetBytes(target.Host);
        var useDomain = mode == ProxyMode.Socks5h || (!IPAddress.TryParse(target.Host, out _));
        if (useDomain)
        {
            if (hostBytes.Length is 0 or > 255) throw new IOException("SOCKS5 target hostname is invalid.");
            var req = new byte[5 + hostBytes.Length + 2];
            req[0] = 0x05; req[1] = 0x01; req[2] = 0x00; req[3] = 0x03; req[4] = (byte)hostBytes.Length;
            hostBytes.CopyTo(req, 5);
            WritePort(req, req.Length - 2, target.Port);
            return req; // Socks5h: ATYP=0x03, NO local DNS resolution
        }
        var ip = IPAddress.Parse(target.Host);
        var family = ip.AddressFamily == AddressFamily.InterNetworkV6 ? 0x04 : 0x01;
        var addr = ip.GetAddressBytes();
        var request = new byte[4 + addr.Length + 2];
        request[0] = 0x05; request[1] = 0x01; request[2] = 0x00; request[3] = (byte)family;
        addr.CopyTo(request, 4);
        WritePort(request, request.Length - 2, target.Port);
        return request;
    }

    private static void WritePort(byte[] buffer, int offset, int port)
    {
        buffer[offset] = (byte)(port >> 8);
        buffer[offset + 1] = (byte)port;
    }

    private static async Task SendAllAsync(Socket socket, byte[] data, CancellationToken ct)
    {
        var sent = 0;
        while (sent < data.Length)
        {
            var n = await socket.SendAsync(data.AsMemory(sent), SocketFlags.None, ct).ConfigureAwait(false);
            if (n == 0) throw new IOException("SOCKS5 connection closed during handshake.");
            sent += n;
        }
    }

    private static async Task<byte[]> ReadExactAsync(Socket socket, int count, CancellationToken ct)
    {
        var buffer = new byte[count];
        var read = 0;
        while (read < count)
        {
            var n = await socket.ReceiveAsync(buffer.AsMemory(read), SocketFlags.None, ct).ConfigureAwait(false);
            if (n == 0) throw new IOException("SOCKS5 connection closed during handshake.");
            read += n;
        }
        return buffer;
    }
}
