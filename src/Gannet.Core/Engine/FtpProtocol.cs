using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Gannet.Core.Models;
using Gannet.Core.Networking;

namespace Gannet.Core.Engine;

/// <summary>FTP login. Empty user/password means anonymous access.</summary>
public sealed record FtpCredentials(string User, string Password)
{
    public static FtpCredentials Anonymous { get; } = new("anonymous", "anonymous@");

    /// <summary>Explicit credentials win over userinfo embedded in the URL.</summary>
    public static FtpCredentials Resolve(Uri uri, string? user = null, string? password = null)
    {
        if (!string.IsNullOrWhiteSpace(user)) return new(user.Trim(), password ?? "");
        var (uriUser, uriPassword) = SplitUserInfo(uri.UserInfo);
        return string.IsNullOrWhiteSpace(uriUser) ? Anonymous : new(uriUser, uriPassword);
    }

    public static (string User, string Password) SplitUserInfo(string? userInfo)
    {
        if (string.IsNullOrEmpty(userInfo)) return ("", "");
        var raw = Uri.UnescapeDataString(userInfo);
        var colon = raw.IndexOf(':');
        return colon < 0 ? (raw, "") : (raw[..colon], raw[(colon + 1)..]);
    }
}

/// <summary>Raised for FTP protocol or login failures; surfaced as the row error text.</summary>
public sealed class FtpProtocolException : IOException
{
    public FtpProtocolException(string message) : base(message) { }
}

/// <summary>
/// Minimal FTP/1.1 client: passive data connections with an active (PORT)
/// fallback, SIZE/MDTM metadata, and REST-based ranged reads. Control and
/// passive data connections can be tunnelled through an HTTP CONNECT or SOCKS
/// proxy. Explicit FTPS is not part of this increment.
/// </summary>
public static class FtpProtocol
{
    public static bool IsFtp(Uri uri) =>
        string.Equals(uri.Scheme, "ftp", StringComparison.OrdinalIgnoreCase);

    public static FtpCredentials CredentialsFor(Uri uri, string? user, string? password) =>
        FtpCredentials.Resolve(uri, user, password);

    public static Task<DownloadJournalData> ProbeAsync(Uri uri, FtpCredentials? credentials,
        CancellationToken ct = default) =>
        ProbeAsync(uri, credentials, null, ct);

    public static async Task<DownloadJournalData> ProbeAsync(Uri uri, FtpCredentials? credentials,
        FtpProxySettings? proxy, CancellationToken ct = default)
    {
        if (!IsFtp(uri)) throw new ArgumentException("Not an FTP URL.", nameof(uri));
        var path = CommandPath(uri);
        var creds = credentials ?? FtpCredentials.Resolve(uri);

        await using var control = await FtpControlConnection.ConnectAsync(uri, creds, proxy, ct);
        var sizeReply = await control.SendAsync($"SIZE {path}", ct);
        if (sizeReply.Code != 213
            || !long.TryParse(sizeReply.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size)
            || size <= 0)
        {
            throw new FtpProtocolException("FTP server did not report the file size (SIZE is unsupported).");
        }

        var modifiedReply = await control.SendAsync($"MDTM {path}", ct);
        var restReply = await control.SendAsync("REST 0", ct);

        return SegmentedDownloader.BuildPlan(
            WithoutUserInfo(uri),
            size,
            restReply.Code == 350,
            null,
            ParseMdtm(modifiedReply));
    }

    public static IFileRangeSource CreateRangeSource(Uri uri, FtpCredentials? credentials,
        FtpProxySettings? proxy = null) =>
        new FtpFileRangeSource(uri, credentials ?? FtpCredentials.Resolve(uri), proxy);

    /// <summary>FTP command path: percent-decoded, no URL ";type=" suffix.</summary>
    internal static string CommandPath(Uri uri)
    {
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        path = Regex.Replace(path, @";type=[aid]$", "", RegexOptions.IgnoreCase);
        return path.Length == 0 ? "/" : path;
    }

    public static Uri WithoutUserInfo(Uri uri)
    {
        if (uri.UserInfo.Length == 0) return uri;
        return new UriBuilder(uri) { UserName = "", Password = "" }.Uri;
    }

    private static string? ParseMdtm(FtpReply reply)
    {
        if (reply.Code != 213) return null;
        var raw = reply.Text.Trim();
        if (raw.Length < 14) return null;
        return DateTime.TryParseExact(raw[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when)
            ? when.ToString("R", CultureInfo.InvariantCulture)
            : null;
    }

    private sealed class FtpFileRangeSource : IFileRangeSource
    {
        private readonly Uri _uri;
        private readonly FtpCredentials _credentials;
        private readonly FtpProxySettings? _proxy;

        public FtpFileRangeSource(Uri uri, FtpCredentials credentials, FtpProxySettings? proxy)
        {
            _uri = uri;
            _credentials = credentials;
            _proxy = proxy;
        }

        public Task<Stream> OpenAsync(long from, long to, CancellationToken ct) =>
            FtpControlConnection.OpenReadAsync(_uri, _credentials, from, ct, _proxy);
    }
}

internal sealed record FtpReply(int Code, string Text);

/// <summary>One authenticated FTP control connection.</summary>
internal sealed class FtpControlConnection : IAsyncDisposable
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly string _host;
    private readonly FtpProxySettings? _proxy;
    private bool _closed;

    private FtpControlConnection(TcpClient client, string host, FtpProxySettings? proxy)
    {
        _client = client;
        _stream = client.GetStream();
        _host = host;
        _proxy = proxy;
    }

    public static async Task<FtpControlConnection> ConnectAsync(
        Uri uri, FtpCredentials credentials, FtpProxySettings? proxy, CancellationToken ct)
    {
        var host = uri.DnsSafeHost;
        var port = uri.IsDefaultPort ? 21 : uri.Port;
        FtpControlConnection? connection = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var client = await FtpProxyConnector.ConnectAsync(host, port, proxy, timeout.Token);
            connection = new FtpControlConnection(client, host, proxy);
            var greeting = await connection.ReadReplyAsync(timeout.Token);
            if (greeting.Code == 120) greeting = await connection.ReadReplyAsync(timeout.Token);
            if (greeting.Code != 220)
                throw new FtpProtocolException($"FTP server rejected the connection: {greeting.Text}");

            var user = string.IsNullOrEmpty(credentials.User) ? FtpCredentials.Anonymous.User : credentials.User;
            var userReply = await connection.SendAsync("USER " + user, timeout.Token);
            if (userReply.Code == 331)
            {
                var passReply = await connection.SendAsync("PASS " + credentials.Password, timeout.Token);
                if (passReply.Code is not (230 or 202))
                    throw new FtpProtocolException($"FTP login failed: {passReply.Text}");
            }
            else if (userReply.Code != 230)
            {
                throw new FtpProtocolException($"FTP login failed: {userReply.Text}");
            }

            var typeReply = await connection.SendAsync("TYPE I", timeout.Token);
            if (typeReply.Code / 100 != 2)
                throw new FtpProtocolException($"FTP server refused binary mode: {typeReply.Text}");
            return connection;
        }
        catch
        {
            if (connection is not null) await connection.DisposeAsync();
            throw;
        }
    }

    public async Task<FtpReply> SendAsync(string command, CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(command + "\r\n");
        await _stream.WriteAsync(payload, ct);
        await _stream.FlushAsync(ct);
        return await ReadReplyAsync(ct);
    }

    public async Task<FtpReply> ReadReplyAsync(CancellationToken ct)
    {
        var first = await ReadLineAsync(ct);
        if (first.Length < 3
            || !int.TryParse(first[..3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
        {
            throw new FtpProtocolException($"Malformed FTP reply: {first}");
        }

        var lines = new List<string> { first };
        if (first.Length > 3 && first[3] == '-')
        {
            var terminator = first[..3] + " ";
            while (true)
            {
                var line = await ReadLineAsync(ct);
                lines.Add(line);
                if (line.StartsWith(terminator, StringComparison.Ordinal)) break;
            }
        }

        var text = string.Join("\n", lines.Select(line => line.Length > 4 ? line[4..] : ""));
        return new FtpReply(code, text);
    }

    public static async Task<Stream> OpenReadAsync(
        Uri uri, FtpCredentials credentials, long from, CancellationToken ct,
        FtpProxySettings? proxy = null)
    {
        var control = await ConnectAsync(uri, credentials, proxy, ct);
        FtpDataChannel? channel = null;
        try
        {
            var restAccepted = false;
            if (from > 0)
            {
                var rest = await control.SendAsync($"REST {from}", ct);
                restAccepted = rest.Code == 350;
            }

            channel = await control.OpenDataChannelAsync(ct);
            var retr = await control.SendAsync($"RETR {FtpProtocol.CommandPath(uri)}", ct);
            if (retr.Code is not (125 or 150))
                throw new FtpProtocolException($"FTP RETR failed: {retr.Text}");

            var dataClient = await channel.AcceptAsync(ct);
            var data = dataClient.GetStream();
            if (from > 0 && !restAccepted)
            {
                // Server cannot seek: replay from zero and discard the bytes we
                // already have. Correctness is preserved; the trade-off is that
                // the resumed prefix is transferred again.
                await SkipAsync(data, from, ct);
            }
            return new FtpDownloadStream(data, dataClient, control, channel);
        }
        catch
        {
            channel?.Dispose();
            await control.DisposeAsync();
            throw;
        }
    }

    private static async Task SkipAsync(Stream stream, long count, CancellationToken ct)
    {
        var buffer = new byte[64 << 10];
        var remaining = count;
        while (remaining > 0)
        {
            var want = (int)Math.Min(buffer.Length, remaining);
            var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(
                stream, buffer.AsMemory(0, want), ct);
            if (read <= 0)
                throw new FtpProtocolException("FTP server closed the data connection before the resume offset.");
            remaining -= read;
        }
    }

    internal async Task<FtpDataChannel> OpenDataChannelAsync(CancellationToken ct)
    {
        var passive = await SendAsync("PASV", ct);
        if (passive.Code == 229 && TryParseEpsv(passive.Text, out var epsvPort))
        {
            // Some servers (and FTP proxies) answer PASV with an EPSV reply.
            // Through a proxy the data connection targets the FTP host again;
            // the proxy's address is never the server's data address.
            var dataHost = _proxy is null
                ? ((IPEndPoint)_client.Client.RemoteEndPoint!).Address.ToString()
                : _host;
            try
            {
                var data = await FtpProxyConnector.ConnectAsync(dataHost, epsvPort, _proxy, ct);
                return FtpDataChannel.Passive(data);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Fall through to PASV; some servers use EPSV only for IPv6.
            }
        }

        if (passive.Code == 227 && TryParsePasv(passive.Text, out var endpoint))
        {
            string dataHost;
            if (_proxy is not null)
            {
                // Never ask a proxy to connect to an arbitrary PASV address;
                // the control connection's host is the server the user chose.
                dataHost = _host;
            }
            else
            {
                // Some servers advertise 0.0.0.0; use the address that actually
                // delivered the control connection in that case.
                var dataAddress = endpoint.Address;
                if (dataAddress.Equals(IPAddress.Any) || dataAddress.Equals(IPAddress.IPv6Any))
                    dataAddress = ((IPEndPoint)_client.Client.RemoteEndPoint!).Address;
                dataHost = dataAddress.ToString();
            }

            try
            {
                var data = await FtpProxyConnector.ConnectAsync(dataHost, endpoint.Port, _proxy, ct);
                return FtpDataChannel.Passive(data);
            }
            catch (Exception) when (_proxy is null && !ct.IsCancellationRequested)
            {
                // Fall through to active mode; some servers advertise an
                // address that is not reachable from the client.
            }
        }

        if (_proxy is not null)
        {
            throw new FtpProtocolException(
                "FTP proxy requires passive mode (PASV/EPSV), but the server did not provide a usable passive endpoint.");
        }

        var local = ((IPEndPoint)_client.Client.LocalEndPoint!).Address;
        if (local.AddressFamily != AddressFamily.InterNetwork) local = IPAddress.Loopback;
        var listener = new TcpListener(local, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var b = local.GetAddressBytes();
            var reply = await SendAsync(
                $"PORT {b[0]},{b[1]},{b[2]},{b[3]},{port >> 8},{port & 0xFF}", ct);
            if (reply.Code / 100 != 2)
                throw new FtpProtocolException($"FTP server rejected active mode: {reply.Text}");
            return FtpDataChannel.Active(listener);
        }
        catch
        {
            listener.Stop();
            throw;
        }
    }

    private static bool TryParseEpsv(string text, out int port)
    {
        port = 0;
        var match = Regex.Match(text, @"\|\|\|(\d{1,5})\|");
        return match.Success
            && int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out port)
            && port is > 0 and <= 65535;
    }

    private static bool TryParsePasv(string text, out IPEndPoint endpoint)
    {
        endpoint = null!;
        var match = Regex.Match(text, @"(\d{1,3}),(\d{1,3}),(\d{1,3}),(\d{1,3}),(\d{1,3}),(\d{1,3})");
        if (!match.Success) return false;
        var values = new int[6];
        for (var i = 0; i < 6; i++)
        {
            if (!int.TryParse(match.Groups[i + 1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i])
                || values[i] is < 0 or > 255)
            {
                return false;
            }
        }
        var port = (values[4] << 8) | values[5];
        if (port <= 0) return false;
        endpoint = new IPEndPoint(new IPAddress(new[] { (byte)values[0], (byte)values[1], (byte)values[2], (byte)values[3] }), port);
        return true;
    }

    private async Task<string> ReadLineAsync(CancellationToken ct)
    {
        var sb = new StringBuilder(64);
        var one = new byte[1];
        while (true)
        {
            var read = await _stream.ReadAsync(one.AsMemory(0, 1), ct);
            if (read == 0)
                throw new FtpProtocolException("FTP server closed the control connection.");
            if (one[0] == (byte)'\n') break;
            if (one[0] != (byte)'\r') sb.Append((char)one[0]);
            if (sb.Length > 8192)
                throw new FtpProtocolException("FTP reply line is too long.");
        }
        return sb.ToString();
    }

    /// <summary>Reads the transfer reply (226/426/250), sends QUIT, and closes.</summary>
    public async Task FinishAsync()
    {
        if (_closed) return;
        _closed = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            await ReadReplyAsync(timeout.Token);
        }
        catch { }
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            var payload = Encoding.UTF8.GetBytes("QUIT\r\n");
            await _stream.WriteAsync(payload, timeout.Token);
            await _stream.FlushAsync(timeout.Token);
        }
        catch { }
        await DisposeAsync();
    }

    public ValueTask DisposeAsync()
    {
        if (!_closed)
        {
            _closed = true;
            try { _client.Client.Shutdown(SocketShutdown.Both); } catch { }
        }
        try { _stream.Dispose(); } catch { }
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}

/// <summary>Passive (already connected) or active (listening) data channel.</summary>
internal sealed class FtpDataChannel : IDisposable
{
    private readonly TcpClient? _connected;
    private readonly TcpListener? _listener;

    private FtpDataChannel(TcpClient? connected, TcpListener? listener)
    {
        _connected = connected;
        _listener = listener;
    }

    public static FtpDataChannel Passive(TcpClient connected) => new(connected, null);
    public static FtpDataChannel Active(TcpListener listener) => new(null, listener);

    public async Task<TcpClient> AcceptAsync(CancellationToken ct)
    {
        if (_connected is not null) return _connected;
        return await _listener!.AcceptTcpClientAsync(ct);
    }

    public void Dispose()
    {
        _connected?.Dispose();
        try { _listener?.Stop(); } catch { }
    }
}

/// <summary>
/// Stream over one FTP data connection. Disposal drains the final control
/// reply and closes the control connection without blocking the downloader.
/// </summary>
internal sealed class FtpDownloadStream : Stream
{
    private readonly Stream _data;
    private readonly TcpClient _dataClient;
    private readonly FtpControlConnection _control;
    private readonly FtpDataChannel _channel;
    private bool _disposed;

    public FtpDownloadStream(Stream data, TcpClient dataClient,
        FtpControlConnection control, FtpDataChannel channel)
    {
        _data = data;
        _dataClient = dataClient;
        _control = control;
        _channel = channel;
    }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => _data.Read(buffer, offset, count);
    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
        => _data.ReadAsync(buffer, offset, count, ct);
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        => _data.ReadAsync(buffer, ct);
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposed)
        {
            _disposed = true;
            try { _data.Dispose(); } catch { }
            _dataClient.Dispose();
            _channel.Dispose();
            _ = _control.FinishAsync();
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            try { await _data.DisposeAsync(); } catch { }
            _dataClient.Dispose();
            _channel.Dispose();
            await _control.FinishAsync();
        }
        await base.DisposeAsync();
    }
}
