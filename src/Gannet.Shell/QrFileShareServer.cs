using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Gannet.Shell;

/// <summary>
/// Ephemeral LAN HTTP server that streams completed local files to a phone
/// during QR transfer when a download row has no direct HTTP(S) URL.
/// </summary>
internal sealed class QrFileShareServer : IDisposable
{
    private const int MaxHeaderBytes = 16 * 1024;
    private const int StreamChunkBytes = 64 * 1024;
    private const string HealthSegment = "__gannet_health";
    private static readonly TimeSpan HeaderReadTimeout = TimeSpan.FromSeconds(15);
    private static readonly byte[] HeaderTerminator = "\r\n\r\n"u8.ToArray();
    private static readonly byte[] HealthBodyBytes = "gannet-health-ok"u8.ToArray();

    private static readonly Dictionary<string, string> MimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = "video/mp4",
        [".m4v"] = "video/mp4",
        [".mkv"] = "video/x-matroska",
        [".webm"] = "video/webm",
        [".mov"] = "video/quicktime",
        [".avi"] = "video/x-msvideo",
        [".mp3"] = "audio/mpeg",
        [".m4a"] = "audio/mp4",
        [".zip"] = "application/zip",
        [".apk"] = "application/vnd.android.package-archive",
        [".pdf"] = "application/pdf",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".txt"] = "text/plain"
    };

    private sealed record SharedFileEntry(int Id, string FullPath, string SafeName, string Url);

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _token;
    private readonly byte[] _tokenBytes;
    private readonly object _filesLock = new();
    private readonly Dictionary<int, SharedFileEntry> _entries = new();
    private readonly Dictionary<string, int> _pathToId = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _timerLock = new();
    private readonly Task _acceptLoop;

    private int _nextId;
    private Timer? _idleTimer;
    private TimeSpan _idleTimeout;
    private QrPublicTunnel? _tunnel;
    private int _disposed;

    public int Port { get; }
    public string AdvertisedHost { get; }
    public string BaseUrl { get; private set; }
    public string HealthPath => $"/{_token}/{HealthSegment}";
    public bool IsPublic { get; private set; }
    public string? PublicBaseUrl { get; private set; }

    private QrFileShareServer(TcpListener listener, int port, string advertisedHost, string token)
    {
        _listener = listener;
        Port = port;
        AdvertisedHost = advertisedHost;
        _token = token;
        BaseUrl = $"http://{advertisedHost}:{port}/{token}";
        _tokenBytes = Encoding.UTF8.GetBytes(token);
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    public static QrFileShareServer Start(IPAddress? bindAddress = null, string? advertisedHost = null)
    {
        var effectiveBind = bindAddress ?? IPAddress.Any;
        var effectiveHost = string.IsNullOrWhiteSpace(advertisedHost)
            ? FindBestLanIpv4Address()
            : advertisedHost.Trim();

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var listener = new TcpListener(effectiveBind, 0);
        listener.Start();

        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            return new QrFileShareServer(listener, port, effectiveHost, token);
        }
        catch
        {
            try { listener.Stop(); } catch { }
            throw;
        }
    }

    public void SetPublicBaseUrl(string publicBaseUrl)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var normalized = QrPublicTunnel.NormalizeBaseUrl(publicBaseUrl);

        lock (_filesLock)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

            if (_entries.Count > 0)
            {
                throw new InvalidOperationException("Cannot set a public base URL after files have been registered.");
            }

            PublicBaseUrl = normalized;
            BaseUrl = $"{normalized}/{_token}";
            IsPublic = true;
        }
    }

    public void AttachTunnel(QrPublicTunnel tunnel)
    {
        ArgumentNullException.ThrowIfNull(tunnel);

        try
        {
            SetPublicBaseUrl(tunnel.PublicBaseUrl);
        }
        catch
        {
            try { tunnel.Dispose(); } catch { }
            throw;
        }

        QrPublicTunnel? previousTunnel;
        lock (_filesLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                try { tunnel.Dispose(); } catch { }
                throw new ObjectDisposedException(nameof(QrFileShareServer));
            }

            previousTunnel = _tunnel;
            _tunnel = tunnel;
        }

        if (previousTunnel is not null && !ReferenceEquals(previousTunnel, tunnel))
        {
            try { previousTunnel.Dispose(); } catch { }
        }
    }

    public string RegisterFile(string filePath, string fileName)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("File path is required.", nameof(filePath));
        }

        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentException("File name is required.", nameof(fileName));
        }

        var fullPath = Path.GetFullPath(filePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("File not found.", fullPath);
        }

        var safeName = SanitizeFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = SanitizeFileName(fullPath);
        }

        if (string.IsNullOrWhiteSpace(safeName))
        {
            safeName = "download";
        }

        lock (_filesLock)
        {
            if (_pathToId.TryGetValue(fullPath, out var existingId) &&
                _entries.TryGetValue(existingId, out var existing))
            {
                return existing.Url;
            }

            var id = ++_nextId;
            var url = $"{BaseUrl}/{id.ToString(CultureInfo.InvariantCulture)}/{Uri.EscapeDataString(safeName)}";
            var entry = new SharedFileEntry(id, fullPath, safeName, url);
            _entries[id] = entry;
            _pathToId[fullPath] = id;
            return url;
        }
    }

    public static bool CanShareRow(DownloadRow row)
    {
        if (row is null)
        {
            return false;
        }

        if (row.State is not (DownloadState.Completed or DownloadState.Seeding))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(row.TargetPath) || !File.Exists(row.TargetPath))
        {
            return false;
        }

        var isAlreadyUrlShareable =
            string.IsNullOrWhiteSpace(row.StreamType) &&
            !string.IsNullOrWhiteSpace(row.Url) &&
            (row.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
             row.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

        return !isAlreadyUrlShareable;
    }

    public void ArmIdleShutdown(TimeSpan idleTimeout)
    {
        if (idleTimeout <= TimeSpan.Zero)
        {
            return;
        }

        lock (_timerLock)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            _idleTimeout = idleTimeout;
            if (_idleTimer is null)
            {
                _idleTimer = new Timer(static state => ((QrFileShareServer)state!).Dispose(), this, idleTimeout, Timeout.InfiniteTimeSpan);
            }
            else
            {
                _idleTimer.Change(idleTimeout, Timeout.InfiniteTimeSpan);
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }

        Timer? timerToDispose;
        lock (_timerLock)
        {
            timerToDispose = _idleTimer;
            _idleTimer = null;
        }

        try { timerToDispose?.Dispose(); } catch { }

        QrPublicTunnel? tunnelToDispose;
        lock (_filesLock)
        {
            tunnelToDispose = _tunnel;
            _tunnel = null;
        }

        try { tunnelToDispose?.Dispose(); } catch { }
        try { _cts.Dispose(); } catch { }
    }

    private void ResetIdleTimer()
    {
        lock (_timerLock)
        {
            if (Volatile.Read(ref _disposed) != 0 || _idleTimer is null || _idleTimeout <= TimeSpan.Zero)
            {
                return;
            }

            try
            {
                _idleTimer.Change(_idleTimeout, Timeout.InfiniteTimeSpan);
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                client?.Dispose();
                break;
            }
            catch (ObjectDisposedException)
            {
                client?.Dispose();
                break;
            }
            catch (SocketException)
            {
                client?.Dispose();
                if (ct.IsCancellationRequested)
                {
                    break;
                }
            }
            catch
            {
                client?.Dispose();
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken serverCt)
    {
        using var _ = client;
        try
        {
            using var stream = client.GetStream();

            string? rawHeaders;
            using (var headerTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(serverCt))
            {
                headerTimeoutCts.CancelAfter(HeaderReadTimeout);
                rawHeaders = await ReadHeadersAsync(stream, headerTimeoutCts.Token).ConfigureAwait(false);
            }

            if (rawHeaders is null)
            {
                return;
            }

            ResetIdleTimer();

            var lineEnd = rawHeaders.IndexOf("\r\n", StringComparison.Ordinal);
            var requestLine = lineEnd >= 0 ? rawHeaders[..lineEnd] : rawHeaders;
            var tokens = requestLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2)
            {
                await WriteStatusAsync(stream, "400 Bad Request", null, serverCt).ConfigureAwait(false);
                return;
            }

            var method = tokens[0];
            var target = tokens[1];

            var isGet = string.Equals(method, "GET", StringComparison.Ordinal);
            var isHead = string.Equals(method, "HEAD", StringComparison.Ordinal);
            if (!isGet && !isHead)
            {
                await WriteStatusAsync(stream, "405 Method Not Allowed", "Allow: GET, HEAD\r\n", serverCt).ConfigureAwait(false);
                return;
            }

            if (IsHealthRequest(target))
            {
                await WriteHealthResponseAsync(stream, isGet, serverCt).ConfigureAwait(false);
                return;
            }

            if (!TryResolveRequest(target, out var entry))
            {
                await WriteStatusAsync(stream, "404 Not Found", null, serverCt).ConfigureAwait(false);
                return;
            }

            FileStream fileStream;
            try
            {
                fileStream = new FileStream(
                    entry.FullPath,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.Read,
                    StreamChunkBytes,
                    FileOptions.SequentialScan | FileOptions.Asynchronous);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException or IOException)
            {
                await WriteStatusAsync(stream, "404 Not Found", null, serverCt).ConfigureAwait(false);
                return;
            }

            await using (fileStream)
            {
                var length = fileStream.Length;
                var contentType = ResolveContentType(entry.SafeName, entry.FullPath);
                var asciiFallback = BuildAsciiFallback(entry.SafeName);
                var utf8Name = Uri.EscapeDataString(entry.SafeName);

                var headerBlock =
                    "HTTP/1.1 200 OK\r\n" +
                    $"Content-Type: {contentType}\r\n" +
                    $"Content-Length: {length.ToString(CultureInfo.InvariantCulture)}\r\n" +
                    $"Content-Disposition: attachment; filename=\"{asciiFallback}\"; filename*=UTF-8''{utf8Name}\r\n" +
                    "Accept-Ranges: bytes\r\n" +
                    "Cache-Control: no-store\r\n" +
                    "Connection: close\r\n" +
                    "\r\n";

                var headerBytes = Encoding.ASCII.GetBytes(headerBlock);
                await stream.WriteAsync(headerBytes, serverCt).ConfigureAwait(false);

                if (isGet)
                {
                    var buffer = ArrayPool<byte>.Shared.Rent(StreamChunkBytes);
                    try
                    {
                        while (true)
                        {
                            var read = await fileStream.ReadAsync(buffer.AsMemory(0, StreamChunkBytes), serverCt).ConfigureAwait(false);
                            if (read == 0)
                            {
                                break;
                            }

                            await stream.WriteAsync(buffer.AsMemory(0, read), serverCt).ConfigureAwait(false);
                            ResetIdleTimer();
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }
                }

                await stream.FlushAsync(serverCt).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
        {
            // Expected on client disconnect, read timeout, or server shutdown.
        }
        catch
        {
            // Never crash the background server loop on unexpected per-request errors.
        }
    }

    private static async Task<string?> ReadHeadersAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(MaxHeaderBytes);
        try
        {
            var totalRead = 0;
            while (totalRead < MaxHeaderBytes)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(totalRead, MaxHeaderBytes - totalRead), ct).ConfigureAwait(false);
                if (read == 0)
                {
                    return null;
                }

                totalRead += read;
                var endIdx = buffer.AsSpan(0, totalRead).IndexOf(HeaderTerminator);
                if (endIdx >= 0)
                {
                    return Encoding.ASCII.GetString(buffer, 0, endIdx);
                }
            }

            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private bool IsHealthRequest(string target)
    {
        var queryIdx = target.IndexOf('?');
        var path = queryIdx >= 0 ? target[..queryIdx] : target;
        if (!path.StartsWith('/'))
        {
            return false;
        }

        var segments = path[1..].Split('/');
        if (segments.Length != 2 || !string.Equals(segments[1], HealthSegment, StringComparison.Ordinal))
        {
            return false;
        }

        var candidateTokenBytes = Encoding.UTF8.GetBytes(segments[0]);
        return CryptographicOperations.FixedTimeEquals(_tokenBytes, candidateTokenBytes);
    }

    private static async Task WriteHealthResponseAsync(NetworkStream stream, bool includeBody, CancellationToken ct)
    {
        var headerBlock =
            "HTTP/1.1 200 OK\r\n" +
            "Content-Type: text/plain; charset=utf-8\r\n" +
            $"Content-Length: {HealthBodyBytes.Length.ToString(CultureInfo.InvariantCulture)}\r\n" +
            "X-Gannet-Share: ok\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n" +
            "\r\n";

        var headerBytes = Encoding.ASCII.GetBytes(headerBlock);
        await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);

        if (includeBody)
        {
            await stream.WriteAsync(HealthBodyBytes, ct).ConfigureAwait(false);
        }

        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private bool TryResolveRequest(string target, out SharedFileEntry entry)
    {
        entry = default!;

        var queryIdx = target.IndexOf('?');
        var path = queryIdx >= 0 ? target[..queryIdx] : target;
        if (!path.StartsWith('/'))
        {
            return false;
        }

        var segments = path[1..].Split('/');
        if (segments.Length != 3)
        {
            return false;
        }

        var candidateTokenBytes = Encoding.UTF8.GetBytes(segments[0]);
        if (!CryptographicOperations.FixedTimeEquals(_tokenBytes, candidateTokenBytes))
        {
            return false;
        }

        if (!int.TryParse(segments[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id))
        {
            return false;
        }

        lock (_filesLock)
        {
            return _entries.TryGetValue(id, out entry!);
        }
    }

    private static async Task WriteStatusAsync(NetworkStream stream, string statusLine, string? extraHeaders, CancellationToken ct)
    {
        var text =
            $"HTTP/1.1 {statusLine}\r\n" +
            (extraHeaders ?? string.Empty) +
            "Content-Length: 0\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n" +
            "\r\n";

        var bytes = Encoding.ASCII.GetBytes(text);
        await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static string ResolveContentType(string safeName, string fullPath)
    {
        var ext = Path.GetExtension(safeName);
        if (string.IsNullOrEmpty(ext))
        {
            ext = Path.GetExtension(fullPath);
        }

        if (!string.IsNullOrEmpty(ext) && MimeTypes.TryGetValue(ext, out var mime))
        {
            return mime;
        }

        return "application/octet-stream";
    }

    private static string SanitizeFileName(string pathOrName)
    {
        var name = Path.GetFileName(pathOrName);
        if (string.IsNullOrEmpty(name))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            if (!char.IsControl(c))
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static string BuildAsciiFallback(string fileName)
    {
        var sb = new StringBuilder(fileName.Length);
        foreach (var c in fileName)
        {
            if (c < 0x20 || c > 0x7E || c == '"' || c == '\\')
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.Length > 0 ? sb.ToString() : "download";
    }

    private static string FindBestLanIpv4Address()
    {
        IPAddress? bestAddress = null;
        int bestGatewayScore = -1;
        int bestTypeScore = -1;

        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            IPInterfaceProperties ipProps;
            try
            {
                ipProps = ni.GetIPProperties();
            }
            catch
            {
                continue;
            }

            var hasGateway = ipProps.GatewayAddresses.Count > 0;
            var gatewayScore = hasGateway ? 1 : 0;
            var typeScore = ni.NetworkInterfaceType switch
            {
                NetworkInterfaceType.Wireless80211 => 2,
                NetworkInterfaceType.Ethernet => 1,
                _ => 0
            };

            foreach (var unicast in ipProps.UnicastAddresses)
            {
                var addr = unicast.Address;
                if (addr.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }

                var bytes = addr.GetAddressBytes();
                if (bytes[0] == 127 || (bytes[0] == 169 && bytes[1] == 254) || IPAddress.Any.Equals(addr))
                {
                    continue;
                }

                if (gatewayScore > bestGatewayScore ||
                    (gatewayScore == bestGatewayScore && typeScore > bestTypeScore))
                {
                    bestAddress = addr;
                    bestGatewayScore = gatewayScore;
                    bestTypeScore = typeScore;
                }
            }
        }

        if (bestAddress is null)
        {
            throw new InvalidOperationException(
                "No local network connection was found. Connect this PC and the phone to the same Wi-Fi network.");
        }

        return bestAddress.ToString();
    }
}
