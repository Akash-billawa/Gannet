using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// Loopback HTTP stream bridge between the browser extension (for browser-internal
// decrypted streams such as Telegram Web Service Worker /k/d/*, /a/download/*,
// and in-page blob: downloads) and Gannet.Shell's download runner.
//
// Security model:
// - Binds strictly to 127.0.0.1 on an ephemeral port.
// - Control endpoint (/api/open) authenticates callers via a CSPRNG secret
//   written alongside port+pid to the user-scoped ProfileRoot stream-bridge.json.
// - Per-session CSPRNG tokens isolate push/finish/cancel vs download endpoints.
// - Writes temporary bytes only under ProfileRoot/streams/ with sanitized filenames
//   and automatic pruning on completion, cancellation, or startup recovery.
public sealed class BrowserStreamServer : IDisposable
{
    public static BrowserStreamServer? Current { get; private set; }

    private static readonly TimeSpan DownloadReadIdleTimeout = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions JsonInsensitive = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions JsonCamel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string _streamsDir;
    private readonly string _bridgeMetaPath;
    private readonly string _bridgeSecret;
    private readonly Action<CaptureItem> _onStreamOpened;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<string, BrowserStreamSession> _sessions = new(StringComparer.Ordinal);
    private readonly Task _acceptLoop;
    private readonly Timer _cleanupTimer;
    private bool _disposed;

    public int Port { get; }

    public BrowserStreamServer(Action<CaptureItem> onStreamOpened, string? rootOverride = null)
    {
        _onStreamOpened = onStreamOpened ?? throw new ArgumentNullException(nameof(onStreamOpened));
        var root = string.IsNullOrWhiteSpace(rootOverride) ? ProfileRoot.Root : rootOverride;
        _streamsDir = Path.Combine(root, "streams");
        _bridgeMetaPath = Path.Combine(root, "stream-bridge.json");
        _bridgeSecret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

        Directory.CreateDirectory(_streamsDir);
        PruneStaleTempFiles();

        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

        WriteBridgeMetadata();
        Current = this;

        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
        _cleanupTimer = new Timer(_ => PruneExpiredSessions(), null, TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2));
    }

    private void WriteBridgeMetadata()
    {
        try
        {
            var payload = new
            {
                port = Port,
                token = _bridgeSecret,
                pid = Environment.ProcessId
            };
            var tmp = _bridgeMetaPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(payload, JsonCamel));
            File.Move(tmp, _bridgeMetaPath, overwrite: true);
        }
        catch { }
    }

    private void PruneStaleTempFiles()
    {
        try
        {
            foreach (var file in Directory.GetFiles(_streamsDir, "bridge-*.tmp"))
            {
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(5))
                    {
                        File.Delete(file);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    private void PruneExpiredSessions()
    {
        var now = DateTimeOffset.UtcNow;
        var activePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kv in _sessions)
        {
            var s = kv.Value;
            var maxIdle = s.Completed ? TimeSpan.FromMinutes(30) : TimeSpan.FromMinutes(10);
            if (now - s.LastActivityUtc > maxIdle && s.ActiveReaders == 0)
            {
                if (_sessions.TryRemove(kv.Key, out var removed))
                {
                    removed.CancelAndDelete();
                }
            }
            else
            {
                activePaths.Add(s.TempFilePath);
            }
        }

        try
        {
            foreach (var file in Directory.GetFiles(_streamsDir, "bridge-*.tmp"))
            {
                if (activePaths.Contains(file)) continue;
                try
                {
                    if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(15))
                    {
                        File.Delete(file);
                    }
                }
                catch { }
            }
        }
        catch { }
    }

    public void CancelSession(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return;
        if (_sessions.TryRemove(sessionId, out var session))
        {
            session.CancelAndDelete();
        }
    }

    public void CancelByDownloadUrl(string? downloadUrl)
    {
        var id = ExtractSessionIdFromDownloadUrl(downloadUrl);
        if (id is not null) CancelSession(id);
    }

    public void CompleteAndCleanupByDownloadUrl(string? downloadUrl)
    {
        var id = ExtractSessionIdFromDownloadUrl(downloadUrl);
        if (id is not null && _sessions.TryRemove(id, out var session))
        {
            session.DisposeFiles();
        }
    }

    private static string? ExtractSessionIdFromDownloadUrl(string? downloadUrl)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl)) return null;
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri)) return null;
        const string prefix = "/download/";
        if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var id = uri.AbsolutePath.Substring(prefix.Length).Trim('/');
        return id.Length > 0 ? id : null;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient? client = null;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException)
            {
                client?.Dispose();
                break;
            }
            catch
            {
                client?.Dispose();
                try { await Task.Delay(50, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            client.NoDelay = true;
            await using var stream = client.GetStream();

            var req = await ReadHttpRequestHeadAsync(stream, ct).ConfigureAwait(false);
            if (req is null) return;

            try
            {
                if (req.Method == "POST" && req.Path == "/api/open")
                {
                    await HandleOpenAsync(stream, req, ct).ConfigureAwait(false);
                }
                else if (req.Method == "POST" && req.Path.StartsWith("/push/", StringComparison.Ordinal))
                {
                    var id = req.Path.Substring("/push/".Length);
                    await HandlePushAsync(stream, req, id, ct).ConfigureAwait(false);
                }
                else if (req.Method == "POST" && req.Path.StartsWith("/finish/", StringComparison.Ordinal))
                {
                    var id = req.Path.Substring("/finish/".Length);
                    await HandleFinishAsync(stream, req, id, ct).ConfigureAwait(false);
                }
                else if (req.Method == "POST" && req.Path.StartsWith("/cancel/", StringComparison.Ordinal))
                {
                    var id = req.Path.Substring("/cancel/".Length);
                    await HandleCancelAsync(stream, req, id, ct).ConfigureAwait(false);
                }
                else if (req.Method is "GET" or "HEAD" && req.Path.StartsWith("/download/", StringComparison.Ordinal))
                {
                    var id = req.Path.Substring("/download/".Length);
                    await HandleDownloadAsync(stream, req, id, req.Method == "HEAD", ct).ConfigureAwait(false);
                }
                else
                {
                    await SendJsonAsync(stream, 404, "Not Found", "{\"ok\":false,\"error\":\"not_found\"}", ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch
            {
                try
                {
                    await SendJsonAsync(stream, 500, "Internal Server Error", "{\"ok\":false,\"error\":\"server_error\"}", ct).ConfigureAwait(false);
                }
                catch { }
            }
            finally
            {
                await GracefulCloseAsync(client, stream, req, ct).ConfigureAwait(false);
            }
        }
    }

    private static async Task GracefulCloseAsync(TcpClient client, NetworkStream stream, HttpReqHead req, CancellationToken ct)
    {
        try
        {
            // Half-close our send side so TCP FIN follows the HTTP response immediately.
            try { client.Client.Shutdown(SocketShutdown.Send); } catch { }

            // Drain any unconsumed request body (e.g., on early 403/404/410) so Winsock does not emit RST.
            if (!req.BodyConsumed)
            {
                long remaining = 0;
                var te = req.Header("transfer-encoding");
                var clText = req.Header("content-length");
                if (!string.IsNullOrEmpty(clText)
                    && long.TryParse(clText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cl)
                    && cl > 0)
                {
                    remaining = Math.Min(cl, 2L * 1024 * 1024);
                }
                else if (!string.IsNullOrEmpty(te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
                {
                    remaining = 512L * 1024;
                }

                if (remaining > 0)
                {
                    using var drainCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    drainCts.CancelAfter(500);
                    var scratch = new byte[8192];
                    while (remaining > 0)
                    {
                        var toRead = (int)Math.Min(scratch.Length, remaining);
                        var n = await stream.ReadAsync(scratch.AsMemory(0, toRead), drainCts.Token).ConfigureAwait(false);
                        if (n <= 0) break;
                        remaining -= n;
                    }
                }
            }
        }
        catch { }
    }

    private async Task HandleOpenAsync(NetworkStream stream, HttpReqHead req, CancellationToken ct)
    {
        if (!FixedTimeEquals(req.Header("x-gannet-bridge-token"), _bridgeSecret))
        {
            await SendJsonAsync(stream, 403, "Forbidden", "{\"ok\":false,\"error\":\"unauthorized\"}", ct).ConfigureAwait(false);
            return;
        }

        var bodyBytes = await ReadFixedOrChunkedBodyAsync(stream, req, maxBytes: 256 * 1024, ct).ConfigureAwait(false);
        if (bodyBytes is null)
        {
            await SendJsonAsync(stream, 400, "Bad Request", "{\"ok\":false,\"error\":\"invalid_body\"}", ct).ConfigureAwait(false);
            return;
        }

        OpenStreamRequest? openReq;
        try
        {
            openReq = JsonSerializer.Deserialize<OpenStreamRequest>(bodyBytes, JsonInsensitive);
        }
        catch
        {
            await SendJsonAsync(stream, 400, "Bad Request", "{\"ok\":false,\"error\":\"invalid_json\"}", ct).ConfigureAwait(false);
            return;
        }

        if (openReq is null)
        {
            await SendJsonAsync(stream, 400, "Bad Request", "{\"ok\":false,\"error\":\"empty_request\"}", ct).ConfigureAwait(false);
            return;
        }

        var rawUrl = (openReq.Url ?? "").Trim();
        var displayUrl = rawUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || rawUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || rawUrl.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
            ? rawUrl
            : "https://web.telegram.org/";

        var rawName = SanitizeFileName((openReq.Name ?? "").Trim());
        if (string.IsNullOrWhiteSpace(rawName))
        {
            rawName = "download_" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + ".bin";
        }

        var session = new BrowserStreamSession(
            id: Guid.NewGuid().ToString("N"),
            pushToken: Convert.ToHexString(RandomNumberGenerator.GetBytes(24)),
            downloadToken: Convert.ToHexString(RandomNumberGenerator.GetBytes(24)),
            tempFilePath: Path.Combine(_streamsDir, $"bridge-{Guid.NewGuid():N}.tmp"),
            displayUrl: displayUrl,
            fileName: rawName,
            expectedSize: openReq.FileSize > 0 ? openReq.FileSize : -1,
            mime: string.IsNullOrWhiteSpace(openReq.Mime) ? "application/octet-stream" : openReq.Mime.Trim(),
            referrer: openReq.Referrer?.Trim() ?? "",
            source: openReq.Source?.Trim() ?? "browser");

        _sessions[session.Id] = session;

        var downloadUrl = $"http://127.0.0.1:{Port}/download/{session.Id}?token={session.DownloadToken}";
        var captureItem = new CaptureItem(
            Url: session.DisplayUrl,
            Referrer: session.Referrer,
            Name: session.FileName,
            Kind: "",
            Stream: "browser-stream",
            UserAgent: openReq.UserAgent?.Trim() ?? "",
            FileSize: session.ExpectedSize > 0 ? session.ExpectedSize : 0,
            Mime: session.Mime,
            Source: session.Source,
            StreamBridgeUrl: downloadUrl,
            StreamId: session.Id);

        _onStreamOpened(captureItem);

        var reply = JsonSerializer.Serialize(new
        {
            ok = true,
            streamId = session.Id,
            token = session.PushToken,
            pushUrl = $"http://127.0.0.1:{Port}/push/{session.Id}",
            finishUrl = $"http://127.0.0.1:{Port}/finish/{session.Id}",
            cancelUrl = $"http://127.0.0.1:{Port}/cancel/{session.Id}"
        }, JsonCamel);

        await SendJsonAsync(stream, 200, "OK", reply, ct).ConfigureAwait(false);
    }

    private async Task HandlePushAsync(NetworkStream stream, HttpReqHead req, string id, CancellationToken ct)
    {
        if (!_sessions.TryGetValue(id, out var session))
        {
            await SendJsonAsync(stream, 410, "Gone", "{\"ok\":false,\"error\":\"cancelled\"}", ct).ConfigureAwait(false);
            return;
        }
        if (!FixedTimeEquals(req.Header("x-gannet-stream-token"), session.PushToken))
        {
            await SendJsonAsync(stream, 403, "Forbidden", "{\"ok\":false,\"error\":\"unauthorized\"}", ct).ConfigureAwait(false);
            return;
        }
        if (session.Cancelled || session.Completed)
        {
            await SendJsonAsync(stream, 410, "Gone", "{\"ok\":false,\"error\":\"cancelled\"}", ct).ConfigureAwait(false);
            return;
        }

        // Stream incoming chunk directly (up to 16 MiB per push call)
        var chunk = await ReadFixedOrChunkedBodyAsync(stream, req, maxBytes: 16 * 1024 * 1024, ct).ConfigureAwait(false);
        if (chunk is null)
        {
            await SendJsonAsync(stream, 400, "Bad Request", "{\"ok\":false,\"error\":\"bad_chunk\"}", ct).ConfigureAwait(false);
            return;
        }

        if (session.Cancelled)
        {
            await SendJsonAsync(stream, 410, "Gone", "{\"ok\":false,\"error\":\"cancelled\"}", ct).ConfigureAwait(false);
            return;
        }

        try
        {
            await session.AppendBytesAsync(chunk, ct).ConfigureAwait(false);
            await SendJsonAsync(stream, 200, "OK", $"{{\"ok\":true,\"bytesWritten\":{session.BytesWritten}}}", ct).ConfigureAwait(false);
        }
        catch
        {
            await SendJsonAsync(stream, 410, "Gone", "{\"ok\":false,\"error\":\"cancelled\"}", ct).ConfigureAwait(false);
        }
    }

    private async Task HandleFinishAsync(NetworkStream stream, HttpReqHead req, string id, CancellationToken ct)
    {
        if (!_sessions.TryGetValue(id, out var session))
        {
            await SendJsonAsync(stream, 410, "Gone", "{\"ok\":false,\"error\":\"gone\"}", ct).ConfigureAwait(false);
            return;
        }
        if (!FixedTimeEquals(req.Header("x-gannet-stream-token"), session.PushToken))
        {
            await SendJsonAsync(stream, 403, "Forbidden", "{\"ok\":false,\"error\":\"unauthorized\"}", ct).ConfigureAwait(false);
            return;
        }

        var bodyBytes = await ReadFixedOrChunkedBodyAsync(stream, req, maxBytes: 16 * 1024, ct).ConfigureAwait(false);
        string? error = null;
        if (bodyBytes is { Length: > 0 })
        {
            try
            {
                using var doc = JsonDocument.Parse(bodyBytes);
                if (doc.RootElement.TryGetProperty("error", out var errProp) && errProp.ValueKind == JsonValueKind.String)
                {
                    error = errProp.GetString();
                }
            }
            catch { }
        }

        session.MarkFinished(error);
        await SendJsonAsync(stream, 200, "OK", "{\"ok\":true}", ct).ConfigureAwait(false);
    }

    private async Task HandleCancelAsync(NetworkStream stream, HttpReqHead req, string id, CancellationToken ct)
    {
        if (!_sessions.TryGetValue(id, out var session))
        {
            await SendJsonAsync(stream, 200, "OK", "{\"ok\":true}", ct).ConfigureAwait(false);
            return;
        }
        if (!FixedTimeEquals(req.Header("x-gannet-stream-token"), session.PushToken))
        {
            await SendJsonAsync(stream, 403, "Forbidden", "{\"ok\":false,\"error\":\"unauthorized\"}", ct).ConfigureAwait(false);
            return;
        }

        if (_sessions.TryRemove(id, out var removed))
        {
            removed.CancelAndDelete();
        }
        await SendJsonAsync(stream, 200, "OK", "{\"ok\":true}", ct).ConfigureAwait(false);
    }

    private async Task HandleDownloadAsync(NetworkStream stream, HttpReqHead req, string id, bool headOnly, CancellationToken ct)
    {
        if (!_sessions.TryGetValue(id, out var session))
        {
            await SendJsonAsync(stream, 404, "Not Found", "{\"ok\":false,\"error\":\"not_found\"}", ct).ConfigureAwait(false);
            return;
        }
        var token = req.QueryParam("token");
        if (!FixedTimeEquals(token, session.DownloadToken))
        {
            await SendJsonAsync(stream, 403, "Forbidden", "{\"ok\":false,\"error\":\"unauthorized\"}", ct).ConfigureAwait(false);
            return;
        }
        if (session.Cancelled || session.StreamError is not null)
        {
            await SendJsonAsync(stream, 410, "Gone", "{\"ok\":false,\"error\":\"cancelled\"}", ct).ConfigureAwait(false);
            return;
        }
        if (session.Completed && session.BytesWritten == 0 && session.ExpectedSize > 0)
        {
            await SendJsonAsync(stream, 502, "Bad Gateway", "{\"ok\":false,\"error\":\"empty_stream\"}", ct).ConfigureAwait(false);
            return;
        }

        session.IncrementReaders();
        try
        {
            var knownTotal = session.Completed
                ? session.BytesWritten
                : (session.ExpectedSize > 0 ? session.ExpectedSize : 0);

            var asciiName = AsciiSafeFileName(session.FileName);
            var utf8Name = Uri.EscapeDataString(session.FileName);
            var contentType = SanitizeHeaderValue(session.Mime, "application/octet-stream");
            var contentDisposition = $"attachment; filename=\"{asciiName}\"; filename*=UTF-8''{utf8Name}";

            long rangeStart = 0;
            long? rangeEnd = null;
            var isPartial = false;

            if (knownTotal > 0 && TryParseSingleByteRange(req.Header("range"), out var parsedRange))
            {
                bool unsatisfiable;
                if (parsedRange.SuffixLength is { } suffixLen)
                {
                    if (suffixLen == 0)
                    {
                        unsatisfiable = true;
                    }
                    else
                    {
                        unsatisfiable = false;
                        rangeStart = Math.Max(0, knownTotal - suffixLen);
                        rangeEnd = knownTotal - 1;
                    }
                }
                else
                {
                    var reqStart = parsedRange.Start!.Value;
                    if (reqStart >= knownTotal)
                    {
                        unsatisfiable = true;
                    }
                    else
                    {
                        unsatisfiable = false;
                        rangeStart = reqStart;
                        rangeEnd = parsedRange.End is { } reqEnd
                            ? Math.Min(reqEnd, knownTotal - 1)
                            : knownTotal - 1;
                    }
                }

                if (unsatisfiable)
                {
                    var sb416 = new StringBuilder();
                    sb416.Append("HTTP/1.1 416 Range Not Satisfiable\r\n");
                    sb416.Append("Accept-Ranges: bytes\r\n");
                    sb416.Append($"Content-Range: bytes */{knownTotal}\r\n");
                    sb416.Append("Content-Length: 0\r\n");
                    sb416.Append("Connection: close\r\n\r\n");
                    var bytes416 = Encoding.ASCII.GetBytes(sb416.ToString());
                    await stream.WriteAsync(bytes416, ct).ConfigureAwait(false);
                    await stream.FlushAsync(ct).ConfigureAwait(false);
                    return;
                }

                isPartial = true;
            }

            var sb = new StringBuilder();
            if (isPartial)
            {
                var contentLength = rangeEnd!.Value - rangeStart + 1;
                sb.Append("HTTP/1.1 206 Partial Content\r\n");
                sb.Append($"Content-Type: {contentType}\r\n");
                sb.Append($"Content-Disposition: {contentDisposition}\r\n");
                sb.Append("Accept-Ranges: bytes\r\n");
                sb.Append($"Content-Range: bytes {rangeStart}-{rangeEnd.Value}/{knownTotal}\r\n");
                sb.Append($"Content-Length: {contentLength}\r\n");
            }
            else
            {
                sb.Append("HTTP/1.1 200 OK\r\n");
                sb.Append($"Content-Type: {contentType}\r\n");
                sb.Append($"Content-Disposition: {contentDisposition}\r\n");
                sb.Append(knownTotal > 0 ? "Accept-Ranges: bytes\r\n" : "Accept-Ranges: none\r\n");
                if (knownTotal > 0)
                {
                    sb.Append($"Content-Length: {knownTotal}\r\n");
                }
            }
            sb.Append("Connection: close\r\n\r\n");

            var headerBytes = Encoding.ASCII.GetBytes(sb.ToString());
            await stream.WriteAsync(headerBytes, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);

            if (headOnly) return;

            var buffer = new byte[65536];
            long offset = rangeStart;
            FileStream? reader = null;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    if (session.Cancelled || session.StreamError is not null)
                    {
                        break;
                    }

                    if (rangeEnd is { } endLimit && offset > endLimit)
                    {
                        await stream.FlushAsync(ct).ConfigureAwait(false);
                        break;
                    }

                    var available = session.BytesWritten;
                    if (offset < available)
                    {
                        reader ??= new FileStream(
                            session.TempFilePath,
                            FileMode.Open,
                            FileAccess.Read,
                            FileShare.ReadWrite | FileShare.Delete,
                            65536,
                            FileOptions.Asynchronous);

                        reader.Position = offset;
                        var maxToRead = available - offset;
                        if (rangeEnd is { } limit)
                        {
                            maxToRead = Math.Min(maxToRead, limit - offset + 1);
                        }
                        var toRead = (int)Math.Min(buffer.Length, maxToRead);
                        if (toRead > 0)
                        {
                            int read;
                            using (var readTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                            {
                                readTimeoutCts.CancelAfter(DownloadReadIdleTimeout);
                                try
                                {
                                    read = await reader.ReadAsync(buffer.AsMemory(0, toRead), readTimeoutCts.Token).ConfigureAwait(false);
                                }
                                catch (OperationCanceledException) when (!ct.IsCancellationRequested && readTimeoutCts.IsCancellationRequested)
                                {
                                    break;
                                }
                            }
                            if (read > 0)
                            {
                                await stream.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                                offset += read;
                                if (rangeEnd is { } endAfterRead && offset > endAfterRead)
                                {
                                    await stream.FlushAsync(ct).ConfigureAwait(false);
                                    break;
                                }
                                continue;
                            }
                        }
                    }

                    if (session.Completed && offset >= session.BytesWritten)
                    {
                        await stream.FlushAsync(ct).ConfigureAwait(false);
                        break;
                    }

                    // Abort stalled session if browser tab died for > 5 minutes without /finish
                    if (DateTimeOffset.UtcNow - session.LastActivityUtc > TimeSpan.FromMinutes(5))
                    {
                        break;
                    }

                    await session.WaitForSignalAsync(TimeSpan.FromMilliseconds(500), ct).ConfigureAwait(false);
                }
            }
            finally
            {
                if (reader is not null)
                {
                    await reader.DisposeAsync().ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (session.DecrementReaders() <= 0 && session.DeleteRequested)
            {
                session.TryDeleteTempFile();
            }
        }
    }

    private readonly record struct ParsedByteRange(long? Start, long? End, long? SuffixLength);

    private static bool TryParseSingleByteRange(string? headerValue, out ParsedByteRange range)
    {
        range = default;
        if (string.IsNullOrWhiteSpace(headerValue)) return false;
        var trimmed = headerValue.Trim();
        if (!trimmed.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase)) return false;
        var spec = trimmed.Substring("bytes=".Length).Trim();
        if (spec.Length == 0 || spec.Contains(',')) return false;

        var dash = spec.IndexOf('-');
        if (dash < 0 || spec.IndexOf('-', dash + 1) >= 0) return false;

        var left = spec.Substring(0, dash).Trim();
        var right = spec.Substring(dash + 1).Trim();
        if (left.Length == 0 && right.Length == 0) return false;

        if (left.Length == 0)
        {
            if (!long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var suffix))
                return false;
            range = new ParsedByteRange(null, null, suffix);
            return true;
        }

        if (!long.TryParse(left, NumberStyles.None, CultureInfo.InvariantCulture, out var start))
            return false;

        if (right.Length == 0)
        {
            range = new ParsedByteRange(start, null, null);
            return true;
        }

        if (!long.TryParse(right, NumberStyles.None, CultureInfo.InvariantCulture, out var end) || start > end)
            return false;

        range = new ParsedByteRange(start, end, null);
        return true;
    }

    private static string? SanitizeFileName(string name)
    {
        var baseName = Path.GetFileName(name.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(baseName) || baseName == "." || baseName == "..") return null;
        var invalid = Path.GetInvalidFileNameChars();
        if (baseName.IndexOfAny(invalid) >= 0)
        {
            foreach (var ch in invalid)
            {
                baseName = baseName.Replace(ch, '-');
            }
        }
        return baseName.Trim();
    }

    private static string AsciiSafeFileName(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (ch is >= ' ' and <= '~' && ch is not ('"' or '\\'))
                sb.Append(ch);
            else if (ch is '"' or '\\')
                sb.Append('_');
            else
                sb.Append('_');
        }
        return sb.Length > 0 ? sb.ToString() : "download.bin";
    }

    private static string SanitizeHeaderValue(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value)) return fallback;
        foreach (var ch in value)
        {
            if (char.IsControl(ch)) return fallback;
        }
        return value.Split(';')[0].Trim();
    }

    private static bool FixedTimeEquals(string? a, string? b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    private static async Task SendJsonAsync(NetworkStream stream, int code, string reason, string json, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var headers = Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {code} {reason}\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
        await stream.WriteAsync(headers, ct).ConfigureAwait(false);
        await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task<HttpReqHead?> ReadHttpRequestHeadAsync(NetworkStream stream, CancellationToken ct)
    {
        var headerBuf = new List<byte>(2048);
        var b = new byte[1];
        while (headerBuf.Count < 64 * 1024)
        {
            var n = await stream.ReadAsync(b.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (n == 0) return null;
            headerBuf.Add(b[0]);
            var count = headerBuf.Count;
            if (count >= 4
                && headerBuf[count - 4] == '\r'
                && headerBuf[count - 3] == '\n'
                && headerBuf[count - 2] == '\r'
                && headerBuf[count - 1] == '\n')
            {
                break;
            }
        }

        if (headerBuf.Count < 4) return null;
        var text = Encoding.ASCII.GetString(headerBuf.ToArray());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;

        var parts = lines[0].Split(' ', 3);
        if (parts.Length < 2) return null;

        var method = parts[0].ToUpperInvariant();
        var rawTarget = parts[1];
        var qIdx = rawTarget.IndexOf('?');
        var path = qIdx >= 0 ? rawTarget.Substring(0, qIdx) : rawTarget;
        var query = qIdx >= 0 ? rawTarget.Substring(qIdx + 1) : "";

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon <= 0) continue;
            var k = lines[i].Substring(0, colon).Trim();
            var v = lines[i].Substring(colon + 1).Trim();
            headers[k] = v;
        }

        return new HttpReqHead(method, path, query, headers);
    }

    private static async Task<byte[]?> ReadFixedOrChunkedBodyAsync(NetworkStream stream, HttpReqHead req, int maxBytes, CancellationToken ct)
    {
        req.BodyConsumed = true;
        var te = req.Header("transfer-encoding");
        if (!string.IsNullOrEmpty(te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            using var ms = new MemoryStream();
            while (true)
            {
                var line = await ReadLineAsciiAsync(stream, ct).ConfigureAwait(false);
                if (line is null) return null;
                var semi = line.IndexOf(';');
                if (semi >= 0) line = line.Substring(0, semi);
                if (!int.TryParse(line.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var chunkSize) || chunkSize < 0)
                    return null;
                if (chunkSize == 0)
                {
                    await ReadLineAsciiAsync(stream, ct).ConfigureAwait(false); // trailing empty line
                    return ms.ToArray();
                }
                if (ms.Length + chunkSize > maxBytes) return null;
                var buf = new byte[chunkSize];
                if (!await ReadExactAsync(stream, buf, ct).ConfigureAwait(false)) return null;
                ms.Write(buf, 0, buf.Length);
                await ReadLineAsciiAsync(stream, ct).ConfigureAwait(false); // CRLF
            }
        }

        var clText = req.Header("content-length");
        if (string.IsNullOrEmpty(clText)) return Array.Empty<byte>();
        if (!int.TryParse(clText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var cl) || cl < 0 || cl > maxBytes)
            return null;
        if (cl == 0) return Array.Empty<byte>();
        var data = new byte[cl];
        return await ReadExactAsync(stream, data, ct).ConfigureAwait(false) ? data : null;
    }

    private static async Task<bool> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int readTotal = 0;
        while (readTotal < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(readTotal, buffer.Length - readTotal), ct).ConfigureAwait(false);
            if (n == 0) return false;
            readTotal += n;
        }
        return true;
    }

    private static async Task<string?> ReadLineAsciiAsync(Stream stream, CancellationToken ct)
    {
        var bytes = new List<byte>(64);
        var b = new byte[1];
        while (bytes.Count < 4096)
        {
            var n = await stream.ReadAsync(b.AsMemory(0, 1), ct).ConfigureAwait(false);
            if (n == 0) return null;
            if (b[0] == '\n')
            {
                if (bytes.Count > 0 && bytes[bytes.Count - 1] == '\r') bytes.RemoveAt(bytes.Count - 1);
                return Encoding.ASCII.GetString(bytes.ToArray());
            }
            bytes.Add(b[0]);
        }
        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (ReferenceEquals(Current, this)) Current = null;

        try { _cleanupTimer.Dispose(); } catch { }
        try { _cts.Cancel(); } catch { }
        try { _listener.Stop(); } catch { }
        foreach (var kv in _sessions)
        {
            kv.Value.CancelAndDelete();
        }
        _sessions.Clear();
        try { if (File.Exists(_bridgeMetaPath)) File.Delete(_bridgeMetaPath); } catch { }
        _cts.Dispose();
    }

    private sealed class HttpReqHead(string method, string path, string query, Dictionary<string, string> headers)
    {
        public string Method => method;
        public string Path => path;
        public bool BodyConsumed { get; set; }
        public string Header(string name) => headers.TryGetValue(name, out var v) ? v : "";
        public string? QueryParam(string name)
        {
            if (string.IsNullOrEmpty(query)) return null;
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                if (string.Equals(pair.Substring(0, eq), name, StringComparison.Ordinal))
                    return Uri.UnescapeDataString(pair.Substring(eq + 1));
            }
            return null;
        }
    }

    private sealed class OpenStreamRequest
    {
        [JsonPropertyName("url")] public string? Url { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("fileSize")] public long FileSize { get; set; }
        [JsonPropertyName("mime")] public string? Mime { get; set; }
        [JsonPropertyName("referrer")] public string? Referrer { get; set; }
        [JsonPropertyName("source")] public string? Source { get; set; }
        [JsonPropertyName("userAgent")] public string? UserAgent { get; set; }
    }

    private sealed class BrowserStreamSession
    {
        public string Id { get; }
        public string PushToken { get; }
        public string DownloadToken { get; }
        public string TempFilePath { get; }
        public string DisplayUrl { get; }
        public string FileName { get; }
        public long ExpectedSize { get; }
        public string Mime { get; }
        public string Referrer { get; }
        public string Source { get; }

        private readonly object _sync = new();
        private readonly SemaphoreSlim _signal = new(0, int.MaxValue);
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private FileStream? _writer;
        private long _bytesWritten;
        private bool _completed;
        private bool _cancelled;
        private volatile bool _deleteRequested;
        private int _activeReaders;
        private string? _streamError;
        private DateTimeOffset _lastActivityUtc = DateTimeOffset.UtcNow;

        public BrowserStreamSession(
            string id, string pushToken, string downloadToken, string tempFilePath,
            string displayUrl, string fileName, long expectedSize, string mime,
            string referrer, string source)
        {
            Id = id;
            PushToken = pushToken;
            DownloadToken = downloadToken;
            TempFilePath = tempFilePath;
            DisplayUrl = displayUrl;
            FileName = fileName;
            ExpectedSize = expectedSize;
            Mime = mime;
            Referrer = referrer;
            Source = source;
            _writer = new FileStream(TempFilePath, FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete, 65536, FileOptions.Asynchronous);
        }

        public long BytesWritten => Interlocked.Read(ref _bytesWritten);
        public bool Completed { get { lock (_sync) return _completed; } }
        public bool Cancelled { get { lock (_sync) return _cancelled; } }
        public bool DeleteRequested => _deleteRequested;
        public string? StreamError { get { lock (_sync) return _streamError; } }
        public int ActiveReaders => Volatile.Read(ref _activeReaders);
        public DateTimeOffset LastActivityUtc { get { lock (_sync) return _lastActivityUtc; } }

        public void IncrementReaders() => Interlocked.Increment(ref _activeReaders);
        public int DecrementReaders() => Interlocked.Decrement(ref _activeReaders);

        public async Task AppendBytesAsync(byte[] chunk, CancellationToken ct)
        {
            await _writeLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                FileStream? w;
                lock (_sync)
                {
                    if (_cancelled || _completed) throw new ObjectDisposedException(nameof(BrowserStreamSession));
                    w = _writer;
                    _lastActivityUtc = DateTimeOffset.UtcNow;
                }
                if (w is null) throw new ObjectDisposedException(nameof(BrowserStreamSession));
                if (chunk.Length > 0)
                {
                    await w.WriteAsync(chunk, ct).ConfigureAwait(false);
                    await w.FlushAsync(ct).ConfigureAwait(false);
                    Interlocked.Add(ref _bytesWritten, chunk.Length);
                }
                try { _signal.Release(); } catch { }
            }
            finally
            {
                _writeLock.Release();
            }
        }

        public void MarkFinished(string? error)
        {
            FileStream? toClose;
            lock (_sync)
            {
                _completed = true;
                if (!string.IsNullOrWhiteSpace(error)) _streamError = error;
                _lastActivityUtc = DateTimeOffset.UtcNow;
                toClose = _writer;
                _writer = null;
            }
            try { toClose?.Flush(); toClose?.Dispose(); } catch { }
            try { _signal.Release(4); } catch { }
        }

        public void CancelAndDelete()
        {
            FileStream? toClose;
            lock (_sync)
            {
                _cancelled = true;
                _deleteRequested = true;
                _lastActivityUtc = DateTimeOffset.UtcNow;
                toClose = _writer;
                _writer = null;
            }
            try { toClose?.Dispose(); } catch { }
            TryDeleteTempFile();
            try { _signal.Release(4); } catch { }
        }

        public void DisposeFiles()
        {
            FileStream? toClose;
            lock (_sync)
            {
                _completed = true;
                _deleteRequested = true;
                toClose = _writer;
                _writer = null;
            }
            try { toClose?.Dispose(); } catch { }
            TryDeleteTempFile();
        }

        public void TryDeleteTempFile()
        {
            try { if (File.Exists(TempFilePath)) File.Delete(TempFilePath); } catch { }
        }

        public async Task WaitForSignalAsync(TimeSpan timeout, CancellationToken ct)
        {
            try { await _signal.WaitAsync(timeout, ct).ConfigureAwait(false); } catch { }
        }
    }
}
