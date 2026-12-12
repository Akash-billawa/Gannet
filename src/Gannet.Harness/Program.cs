using System.IO.Pipes;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// M0 crash-window harness: child process that runs a segmented download until the
// parent kills the process mid-flight (or it completes). Journal checkpoint flush
// is issued at 5% progress and every 15 s afterwards (the M0-design flush cadence).
// --nm-send <url> stands in for the browser extension's native messaging host:
// writes one v1 capture envelope to the shell's SID-scoped IPC pipe and exits.
if (GetArg(args, "--magnet-probe") is { } magnetProbe)
{
    var aria = GetArg(args, "--aria2c") ?? "aria2c.exe";
    var timeoutSeconds = int.TryParse(GetArg(args, "--timeout"), out var mt) ? mt : 60;
    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
    var probe = await MagnetMetadataProbe.ScanAsync(aria, magnetProbe, cts.Token);
    Console.WriteLine($"AVAILABLE={probe.Available} ERROR={probe.Error}");
    if (probe.Preview is { } preview)
    {
        Console.WriteLine($"NAME={preview.Name} SIZE={preview.TotalSize} MULTI={preview.MultiFile} FILES={preview.Files.Count}");
        foreach (var file in preview.Files)
        {
            Console.WriteLine($"FILE {file.Index} {file.Length} {file.Path}");
        }
    }
    return;
}

if (GetArg(args, "--mux-test") is { } muxOut)
{
    var v = GetArg(args, "--video")!;
    var a = GetArg(args, "--audio");
    DashMuxer.Mux(v, a, muxOut);
    Console.WriteLine("MUX_OK " + new FileInfo(muxOut).Length);
    return;
}

if (GetArg(args, "--nm-send") is { } captureUrl)
{
    if (!OperatingSystem.IsWindows())
    {
        Console.WriteLine("NM_FAILED");
        return;
    }
    try
    {
        using var pipe = CaptureIpcProtocol.CreateClient(PipeDirection.InOut);
        await pipe.ConnectAsync(5000);
        CaptureIpcProtocol.ValidateConnectedOwner(pipe);
        var envelope = CaptureIpcProtocol.CreateEnvelope("CaptureDownloadRequest", "harness", new { url = captureUrl });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        await CaptureIpcProtocol.WriteFrameAsync(pipe, CaptureIpcProtocol.Serialize(envelope), cts.Token);
        var frame = await CaptureIpcProtocol.ReadFrameAsync(pipe, cts.Token);
        var response = frame is null ? null : CaptureIpcProtocol.ParseResponse(frame);
        Console.WriteLine(response is { InReplyTo: var id, Status: "Accepted" } && id == envelope.MessageId ? "NM_SENT" : "NM_REJECTED");
    }
    catch
    {
        Console.WriteLine("NM_FAILED");
    }
    return;
}

var hlsIdx = Array.FindIndex(args, a => a == "--serve-hls");
if (hlsIdx >= 0)
{
    var nextHls = hlsIdx + 1 < args.Length ? args[hlsIdx + 1] : null;
    if (nextHls is null || nextHls.StartsWith("--")) throw new ArgumentException("serve-hls mode needs a directory");
    var hlsPort = int.TryParse(GetArg(args, "--port"), out var hpr) ? hpr : 8793;
    var hlsSlowMs = int.TryParse(GetArg(args, "--slow-ms"), out var hsl) ? hsl : 0;
    await ServeHlsAsync(nextHls, hlsPort, GetArg(args, "--require-referer"), hlsSlowMs);
    return;
}

var ftpDir = GetArg(args, "--ftp-serve-dir");
if (ftpDir is not null)
{
    // Directory-listing fixture: a small RFC-naive FTP server that answers
    // MLSD (or LIST only, with --ftp-refuse-mlsd) and RETR from real files on
    // disk. It logs one line per command so a smoke can prove how many
    // listings were requested.
    var ftpPort = int.TryParse(GetArg(args, "--port"), out var fpr) ? fpr : 8794;
    var ftpRefuse = args.Contains("--ftp-refuse-mlsd");
    var ftpLog = GetArg(args, "--ftp-log");
    var ftpUser = GetArg(args, "--ftp-user");
    var ftpPass = GetArg(args, "--ftp-pass");
    await ServeFtpAsync(ftpDir, ftpPort, ftpRefuse, ftpLog, ftpUser, ftpPass);
    return;
}

var serveIdx = Array.FindIndex(args, a => a == "--serve");
if (serveIdx >= 0)
{
    var next = serveIdx + 1 < args.Length ? args[serveIdx + 1] : null;
    var servePath = next is { } n && !n.StartsWith("--") ? n : GetArg(args, "--file");
    if (servePath is null) throw new ArgumentException("serve mode needs a file path");
    var port = int.TryParse(GetArg(args, "--port"), out var pr) ? pr : 8792;
    var delayMs = int.TryParse(GetArg(args, "--delay-ms"), out var dl) ? dl : 0;
    var serveUser = GetArg(args, "--serve-user");
    var servePass = GetArg(args, "--serve-pass");
    var requireReferer = GetArg(args, "--require-referer");
    await ServeFileAsync(servePath, port, delayMs, serveUser, servePass, requireReferer);
    return;
}

// HTTP forward proxy for profile-set E2E: answers HEAD/GET (including
// proxy-style absolute-URI requests) by streaming the payload file, and
// CONNECT tunnels... nothing (plain-http downloads are the E2E target).
if (int.TryParse(GetArg(args, "--http-proxy"), out var hpPort))
{
    var payload = GetArg(args, "--file")
        ?? GetArg(args, "--serve")
        ?? throw new ArgumentException("proxy mode needs a payload file");
    await ServeHttpProxyAsync(payload, hpPort);
    return;
}

// SOCKS5 tunnel for profile-set E2E: performs the handshake, logs each
// CONNECT to a report (so the test can prove the client routed through this
// proxy), then pipes raw bytes between client and the requested host:port.
if (int.TryParse(GetArg(args, "--socks5"), out var s5Port))
{
    await ServeSocks5Async(s5Port, GetArg(args, "--socks5-report"));
    return;
}

var url = GetArg(args, "--url") ?? throw new ArgumentException("missing --url");
var journal = GetArg(args, "--journal") ?? throw new ArgumentException("missing --journal");
var target = GetArg(args, "--target") ?? throw new ArgumentException("missing --target");
var connections = int.TryParse(GetArg(args, "--conns"), out var c) ? c : 8;

using var http = new HttpClient();
var plan = await SegmentedDownloader.ProbeAsync(http, new Uri(url));
var options = new SegmentedDownloaderOptions { ConnectionCount = connections };
var downloader = new SegmentedDownloader(http, plan, journal, options);

var checkpointFlushed = false;
var nextReport = 0.0;
var lastFlush = Stopwatch.StartNew();
downloader.Progress += p =>
{
    if (p.Ratio >= nextReport)
    {
        Console.WriteLine($"PROGRESS {p.Ratio:F3}");
        nextReport = Math.Floor(p.Ratio * 100 + 1) / 100.0;
    }
    if (!checkpointFlushed && p.Ratio >= 0.05)
    {
        checkpointFlushed = true;
        downloader.Flush();
        Console.WriteLine("CHECKPOINT_FLUSH");
        lastFlush.Restart();
    }
    else if (checkpointFlushed && lastFlush.Elapsed >= TimeSpan.FromSeconds(15))
    {
        downloader.Flush();
        Console.WriteLine("CHECKPOINT_FLUSH");
        lastFlush.Restart();
    }
};

var result = await downloader.RunAsync(target);
Console.WriteLine($"DONE completed={result.Completed} cancelled={result.Cancelled} error={result.Error ?? "-"}");

static string? GetArg(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (args[i] == name) return args[i + 1];
    }
    return null;
}

// Range-capable local file server used for deterministic UI smoke tests and for
// when the engine's no-Range path needs an opposite-case check in the shell.
static async Task ServeFileAsync(string servePath, int port, int delayMs, string? user = null,
    string? pass = null, string? requireReferer = null)
{
    var filePath = Path.GetFullPath(servePath);
    var length = new FileInfo(filePath).Length;
    var listener = new HttpListener();
    listener.Prefixes.Add($"http://127.0.0.1:{port}/download/");
    listener.Start();
    Console.WriteLine($"SERVING {filePath} len={length} port={port} auth={(user != null)} referer={(requireReferer ?? "-")}");
    while (true)
    {
        var ctx = await listener.GetContextAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                if (requireReferer is not null
                    && !string.Equals(ctx.Request.Headers["Referer"], requireReferer, StringComparison.Ordinal))
                {
                    // Media hotlink gate: no (or wrong) embedding page -> 403.
                    ctx.Response.StatusCode = 403;
                    ctx.Response.Close();
                    return;
                }
                if (user != null)
                {
                    // Basic-auth gate: 401 + WWW-Authenticate when Authorization
                    // is missing or wrong; the download itself never leaks.
                    var header = ctx.Request.Headers["Authorization"];
                    var authOk = header is not null && header.StartsWith("Basic ")
                        && Convert.ToBase64String(Encoding.ASCII.GetBytes(user + ":" + (pass ?? "")))
                            == header["Basic ".Length..].Trim();
                    if (!authOk)
                    {
                        ctx.Response.StatusCode = 401;
                        ctx.Response.Headers[HttpResponseHeader.WwwAuthenticate] = "Basic realm=\"gannet-test\"";
                        ctx.Response.Close();
                        return;
                    }
                }
                await HandleDownloadAsync(ctx, filePath, length, delayMs);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("serve error: " + ex.Message);
                ctx.Response.Abort();
            }
        });
    }
}

static async Task ServeHttpProxyAsync(string payloadPath, int port)
{
    var filePath = Path.GetFullPath(payloadPath);
    var length = new FileInfo(filePath).Length;
    var listener = new HttpListener();
    listener.Prefixes.Add($"http://127.0.0.1:{port}/");
    listener.Start();
    Console.WriteLine($"HTTPPROXY port={port} payload={filePath} len={length}");
    while (true)
    {
        var ctx = await listener.GetContextAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                // Proxy-mode requests arrive as absolute-URI GETs (plain http)
                // or HEAD probes; range and length semantics match --serve.
                await HandleDownloadAsync(ctx, filePath, length, 0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("proxy error: " + ex.Message);
                ctx.Response.Abort();
            }
        });
    }
}

static async Task ServeSocks5Async(int port, string? reportPath)
{
    var listener = new TcpListener(IPAddress.Any, port);
    listener.Start();
    Console.WriteLine($"SOCKS5 port={port} report={reportPath ?? "-"}");
    while (true)
    {
        var client = await listener.AcceptTcpClientAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                await HandleSocks5Async(client, reportPath);
            }
            catch { }
            finally
            {
                client.Dispose();
            }
        });
    }
}

static async Task<byte[]> ReadExactAsync(NetworkStream s, int n)
{
    var buf = new byte[n];
    var off = 0;
    while (off < n)
    {
        var read = await s.ReadAsync(buf.AsMemory(off, n - off));
        if (read <= 0) throw new IOException("socks5 client closed early");
        off += read;
    }
    return buf;
}

static async Task HandleSocks5Async(TcpClient client, string? reportPath)
{
    using var c = client;
    using var stream = c.GetStream();
    // Greeting: VER(0x05), method count, method bytes; accept no-auth.
    if (stream.ReadByte() != 0x05) { stream.WriteByte(0xff); return; }
    var nMethods = stream.ReadByte();
    if (nMethods <= 0) return;
    var greet = await ReadExactAsync(stream, nMethods);
    if (!greet.AsSpan().Contains((byte)0x00))
    {
        stream.WriteByte(0xff);
        return;
    }
    stream.WriteByte(0x05); stream.WriteByte(0x00);

    // Request: VER(1) CMD(1) RSV(1) ATYP(1) + addr + port(2).
    var head = await ReadExactAsync(stream, 4);
    if (head[0] != 0x05 || head[1] != 0x01) { Reply(0x07); return; }
    string host;
    if (head[3] == 0x01) host = new IPAddress((await ReadExactAsync(stream, 4)).ToArray()).ToString();
    else if (head[3] == 0x03)
    {
        var lenBuf = await ReadExactAsync(stream, 1);
        var hostBuf = await ReadExactAsync(stream, lenBuf[0]);
        host = Encoding.ASCII.GetString(hostBuf);
    }
    else if (head[3] == 0x04) host = new IPAddress((await ReadExactAsync(stream, 16)).ToArray()).ToString();
    else { Reply(0x08); return; }
    var portBuf = await ReadExactAsync(stream, 2);
    var targetPort = (portBuf[0] << 8) | portBuf[1];

    if (reportPath is { })
    {
        try { File.AppendAllText(reportPath, $"socks5 CONNECT {host}:{targetPort}\n"); } catch { }
    }

    TcpClient upstream;
    try
    {
        upstream = new TcpClient();
        await upstream.ConnectAsync(host, targetPort);
    }
    catch
    {
        Reply(0x05);
        return;
    }
    Reply(0x00);
    await using var up = upstream.GetStream();
    var clientToUp = stream.CopyToAsync(up);
    var upToClient = up.CopyToAsync(stream);
    // Both directions run together; when either side finishes (the E2E client
    // closes after consuming Content-Length bytes, or upstream EOF) the whole
    // socket pair is torn down - all response bytes are already buffered by
    // then for these tests.
    await Task.WhenAny(clientToUp, upToClient);
    return;

    void Reply(byte b) // binary reply: VER RSV(0) REP(b) ATYP(1) IPv4 0.0.0.0 port 0
    {
        try { stream.Write(new byte[] { 0x05, b, 0x00, 0x01, 0, 0, 0, 0, 0, 0 }, 0, 10); } catch { }
    }
}

/// <summary>
/// FTP fixture used by the Site Grabber FTP-listing smoke. Serves a single
/// read-only directory as MLSD (or LIST when --ftp-refuse-mlsd), streams files
/// with RETR, and appends one log line per command so the report can prove how
/// many listings happened.
/// </summary>
static async Task ServeFtpAsync(string directory, int port, bool refuseMlsd,
    string? logPath, string? user, string? password)
{
    var root = Path.GetFullPath(directory);
    var listener = new TcpListener(IPAddress.Any, port);
    listener.Start();
    Console.WriteLine($"FTP_SERVE port={port} dir={root} refuse_mlsd={refuseMlsd}");

    void Log(string command, string arg)
    {
        if (logPath is null) return;
        try
        {
            var line = $"{DateTime.UtcNow:O} {command}{(arg.Length == 0 ? "" : " " + arg)}";
            File.AppendAllText(logPath, line + "\n");
        }
        catch { }
    }

    while (true)
    {
        TcpClient client;
        try { client = await listener.AcceptTcpClientAsync(); }
        catch (Exception) { return; }

        _ = Task.Run(async () =>
        {
            using (client)
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, false, 1024, leaveOpen: true);

                async Task Reply(string text)
                {
                    await stream.WriteAsync(Encoding.ASCII.GetBytes(text + "\r\n"));
                    await stream.FlushAsync();
                }

                await Reply("220 Gannet FTP smoke fixture");

                TcpListener? passive = null;
                IPEndPoint? activeTarget = null;
                long restOffset = 0;
                var authenticated = false;

                async Task<TcpClient?> OpenDataAsync()
                {
                    if (passive is not null) return await passive.AcceptTcpClientAsync();
                    if (activeTarget is not null)
                    {
                        var data = new TcpClient();
                        await data.ConnectAsync(activeTarget.Address, activeTarget.Port);
                        return data;
                    }
                    return null;
                }

                try
                {
                    while (true)
                    {
                        var line = await reader.ReadLineAsync();
                        if (line is null) break;
                        var space = line.IndexOf(' ');
                        var command = (space < 0 ? line : line[..space]).ToUpperInvariant();
                        var argument = space < 0 ? "" : line[(space + 1)..];
                        Log(command, argument);

                        if (command is "USER" or "PASS")
                        {
                            // No credentials requested: the classic anonymous
                            // dance (331 then 230) is answered so both
                            // credentialed and anonymous clients work.
                            if (user is null)
                            {
                                await Reply(command == "USER" ? "331 Password required" : "230 Logged in");
                                continue;
                            }
                            authenticated = command == "USER" || argument.Length > 0;
                            await Reply("230 Logged in");
                            continue;
                        }
                        if (user is not null && !authenticated)
                        {
                            await Reply("530 Not logged in");
                            continue;
                        }

                        switch (command)
                        {
                            case "TYPE":
                                await Reply("200 Type set to I");
                                break;
                            case "SIZE":
                                var sizePath = SafeResolve(root, argument);
                                await Reply(sizePath is not null && File.Exists(sizePath)
                                    ? $"213 {new FileInfo(sizePath).Length}"
                                    : "550 No such file");
                                break;
                            case "MDTM":
                                var mdtmPath = SafeResolve(root, argument);
                                await Reply(mdtmPath is not null && File.Exists(mdtmPath)
                                    ? "213 20261028120000"
                                    : "550 No such file");
                                break;
                            case "MLSD":
                                if (refuseMlsd) { await Reply("502 MLSD not implemented"); break; }
                                await Reply("150 Opening ASCII mode data connection");
                                var listingData = await OpenDataAsync();
                                if (listingData is not null)
                                {
                                    var listStream = listingData.GetStream();
                                    await listStream.WriteAsync(Encoding.UTF8.GetBytes(BuildMlsd(root, argument)));
                                    await listStream.FlushAsync();
                                    listingData.Dispose();
                                }
                                try { passive?.Stop(); } catch { }
                                passive = null;
                                activeTarget = null;
                                await Reply("226 Transfer complete");
                                break;
                            case "LIST":
                                await Reply("150 Opening ASCII mode data connection");
                                var listData = await OpenDataAsync();
                                if (listData is not null)
                                {
                                    var listStream = listData.GetStream();
                                    await listStream.WriteAsync(Encoding.UTF8.GetBytes(BuildList(root, argument)));
                                    await listStream.FlushAsync();
                                    listData.Dispose();
                                }
                                try { passive?.Stop(); } catch { }
                                passive = null;
                                activeTarget = null;
                                await Reply("226 Transfer complete");
                                break;
                            case "PASV":
                                try { passive?.Stop(); } catch { }
                                passive = new TcpListener(IPAddress.Loopback, 0);
                                passive.Start();
                                var p = ((IPEndPoint)passive.LocalEndpoint).Port;
                                await Reply($"227 Entering Passive Mode (127,0,0,1,{p >> 8},{p & 0xFF})");
                                break;
                            case "PORT":
                                var parts = argument.Split(',');
                                if (parts.Length != 6) { await Reply("501 Bad PORT"); break; }
                                var portBytes = parts.Select(int.Parse).ToArray();
                                activeTarget = new IPEndPoint(
                                    new IPAddress(new byte[] { (byte)portBytes[0], (byte)portBytes[1],
                                        (byte)portBytes[2], (byte)portBytes[3] }),
                                    (portBytes[4] << 8) | portBytes[5]);
                                await Reply("200 PORT command successful");
                                break;
                            case "RETR":
                                var retrPath = SafeResolve(root, argument);
                                if (retrPath is null || !File.Exists(retrPath))
                                {
                                    await Reply("550 No such file");
                                    break;
                                }
                                await Reply("150 Opening binary mode data connection");
                                var retrData = await OpenDataAsync();
                                if (retrData is not null)
                                {
                                    var bytes = await File.ReadAllBytesAsync(retrPath);
                                    var dataStream = retrData.GetStream();
                                    var start = (int)Math.Min(restOffset, bytes.Length);
                                    await dataStream.WriteAsync(bytes.AsMemory(start));
                                    await dataStream.FlushAsync();
                                    retrData.Dispose();
                                }
                                try { passive?.Stop(); } catch { }
                                passive = null;
                                activeTarget = null;
                                restOffset = 0;
                                await Reply("226 Transfer complete");
                                break;
                            case "REST":
                                restOffset = long.TryParse(argument, out var ro) && ro >= 0 ? ro : 0;
                                await Reply("350 Restarting at offset");
                                break;
                            case "ABOR":
                                await Reply("226 Abort successful");
                                break;
                            case "NOOP":
                                await Reply("200 OK");
                                break;
                            case "QUIT":
                                await Reply("221 Goodbye");
                                return;
                            default:
                                await Reply("502 Command not implemented");
                                break;
                        }
                    }
                }
                catch (Exception)
                {
                    // Client disconnected.
                }
                finally
                {
                    try { passive?.Stop(); } catch { }
                }
            }
        });
    }
}

/// <summary>Resolves an FTP command path under the fixture root, or null on traversal.</summary>
static string? SafeResolve(string root, string commandPath)
{
    if (string.IsNullOrWhiteSpace(commandPath)) return root;
    var decoded = Uri.UnescapeDataString(commandPath);
    var normalized = Path.GetFullPath(Path.Combine(root, decoded.TrimStart('/').Replace('/', Path.DirectorySeparatorChar)));
    var rootFull = Path.GetFullPath(root);
    if (!normalized.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return null;
    return normalized;
}

static string BuildMlsd(string root, string commandPath)
{
    var target = SafeResolve(root, commandPath) ?? root;
    var builder = new StringBuilder();
    if (Directory.Exists(target))
    {
        foreach (var directory in Directory.EnumerateDirectories(target)
                     .Select(d => new DirectoryInfo(d)).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append("type=dir;modify=20261028120000; ")
                .Append(directory.Name).Append("\r\n");
        }
        foreach (var file in Directory.EnumerateFiles(target)
                     .Select(f => new FileInfo(f)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append("type=file;size=").Append(file.Length)
                .Append(";modify=20261028120000; ").Append(file.Name).Append("\r\n");
        }
    }
    return builder.ToString();
}

static string BuildList(string root, string commandPath)
{
    var target = SafeResolve(root, commandPath) ?? root;
    var builder = new StringBuilder();
    builder.Append("total ").Append(2).Append("\r\n");
    if (Directory.Exists(target))
    {
        foreach (var directory in Directory.EnumerateDirectories(target)
                     .Select(d => new DirectoryInfo(d)).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append("drwxr-xr-x 1 owner group 0 Oct 28 12:00 ")
                .Append(directory.Name).Append("\r\n");
        }
        foreach (var file in Directory.EnumerateFiles(target)
                     .Select(f => new FileInfo(f)).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append("-rw-r--r-- 1 owner group ").Append(file.Length)
                .Append(" Oct 28 12:00 ").Append(file.Name).Append("\r\n");
        }
    }
    return builder.ToString();
}

static async Task ServeHlsAsync(string directory, int port, string? requireReferer, int slowMs = 0)
{
    var root = Path.GetFullPath(directory);
    var listener = new HttpListener();
    listener.Prefixes.Add($"http://127.0.0.1:{port}/hls/");
    listener.Start();
    Console.WriteLine($"HLS_SERVING root={root} port={port} referer={requireReferer ?? "-"} slowMs={slowMs}");
    while (true)
    {
        var ctx = await listener.GetContextAsync();
        _ = Task.Run(async () =>
        {
            try
            {
                var path = Uri.UnescapeDataString(ctx.Request.Url!.AbsolutePath);
                var relative = path.StartsWith("/hls/") ? path["/hls/".Length..] : path.TrimStart('/');
                // Reject parent-directory segments outright, then combine
                // segment-by-segment so a rooted segment can never discard
                // the serving root. The containment checks below stay
                // authoritative: a plain StartsWith(root) also matches
                // siblings such as "<root>-evil", and the resolved path
                // must be separator-aware contained under root
                // (CodeQL cs/path-injection, alerts #1/#2).
                var segments = relative.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
                var hasDotSegment = false;
                foreach (var segment in segments)
                {
                    if (segment is "." or "..") { hasDotSegment = true; break; }
                }
                var combined = new string[segments.Length + 1];
                combined[0] = root;
                Array.Copy(segments, 0, combined, 1, segments.Length);
                var file = hasDotSegment ? root : Path.GetFullPath(Path.Combine(combined));
                var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
                    || root.EndsWith(Path.AltDirectorySeparatorChar)
                    ? root
                    : root + Path.DirectorySeparatorChar;
                var relativeToRoot = Path.GetRelativePath(root, file);
                if (hasDotSegment
                    || Path.IsPathRooted(relativeToRoot)
                    || relativeToRoot == ".."
                    || relativeToRoot.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                    || !file.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(file))
                {
                    Console.WriteLine($"HLS_REQ {relative} 404");
                    ctx.Response.StatusCode = 404;
                    ctx.Response.Close();
                    return;
                }
                if (requireReferer is not null
                    && !string.Equals(ctx.Request.Headers["Referer"], requireReferer, StringComparison.Ordinal))
                {
                    Console.WriteLine($"HLS_REQ {relative} 403");
                    ctx.Response.StatusCode = 403;
                    ctx.Response.Close();
                    return;
                }
                var bytes = File.ReadAllBytes(file);
                var isHead = ctx.Request.HttpMethod == "HEAD";
                long start = 0;
                long end = bytes.Length - 1;
                var partial = false;
                var range = ctx.Request.Headers["Range"];
                if (!string.IsNullOrEmpty(range))
                {
                    var match = Regex.Match(range, @"^bytes\s*=\s*(\d+)\s*-?\s*(\d*)$");
                    if (match.Success)
                    {
                        start = long.Parse(match.Groups[1].Value);
                        if (match.Groups[2].Value.Length > 0) end = Math.Min(long.Parse(match.Groups[2].Value), end);
                        partial = true;
                    }
                }
                if (bytes.Length == 0 || start >= bytes.Length || start > end)
                {
                    Console.WriteLine($"HLS_REQ {relative} 416");
                    ctx.Response.StatusCode = 416;
                    ctx.Response.Close();
                    return;
                }
                var length = end - start + 1;
                ctx.Response.StatusCode = partial ? 206 : 200;
                ctx.Response.ContentType = Path.GetExtension(file).ToLowerInvariant() switch
                {
                    ".m3u8" => "application/vnd.apple.mpegurl",
                    ".ts" => "video/mp2t",
                    ".m4s" or ".mp4" => "video/mp4",
                    ".key" => "application/octet-stream",
                    _ => "application/octet-stream"
                };
                ctx.Response.ContentLength64 = isHead ? bytes.Length : length;
                ctx.Response.Headers[HttpResponseHeader.AcceptRanges] = "bytes";
                if (partial)
                    ctx.Response.Headers[HttpResponseHeader.ContentRange] = $"bytes {start}-{end}/{bytes.Length}";
                if (!isHead && slowMs > 0)
                {
                    // Test-only throttle: spreads segment delivery so a run can
                    // be paused (and its parts inspected) mid-stream.
                    await Task.Delay(slowMs);
                }
                if (!isHead && length > 0)
                {
                    ctx.Response.OutputStream.Write(bytes, (int)start, (int)length);
                }
                ctx.Response.OutputStream.Close();
                Console.WriteLine($"HLS_REQ {relative} {(partial ? 206 : 200)} len={bytes.Length}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("hls serve error: " + ex.Message);
                try { ctx.Response.Abort(); } catch { }
            }
        });
    }
}

static async Task HandleDownloadAsync(HttpListenerContext ctx, string filePath, long length, int delayMs)
{
    // One line per served request so smoke tests can prove probe counts and
    // the exact byte offsets a resumed (or restarted) download requested.
    Console.WriteLine($"REQ {ctx.Request.HttpMethod} {ctx.Request.RawUrl} range={ctx.Request.Headers["Range"] ?? "-"}");
    var response = ctx.Response;
    response.Headers[HttpResponseHeader.AcceptRanges] = "bytes";
    // Fixed server timestamp so timestamp-stamping tests are deterministic.
    response.Headers[HttpResponseHeader.LastModified] = "Wed, 21 Oct 2026 12:00:00 GMT";
    if (ctx.Request.HttpMethod == "HEAD")
    {
        response.StatusCode = 200;
        response.ContentType = "application/octet-stream";
        response.ContentLength64 = length;
        response.Close();
        return;
    }

    var (start, end, isRange) = ParseRange(ctx.Request.Headers["Range"], length);
    response.StatusCode = isRange ? 206 : 200;
    if (isRange) response.Headers[HttpResponseHeader.ContentRange] = $"bytes {start}-{end}/{length}";
    response.ContentType = "application/octet-stream";
    response.ContentLength64 = end - start + 1;

    var chunk = new byte[64 << 10];
    await using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
    fs.Position = start;
    var remaining = end - start + 1;
    while (remaining > 0)
    {
        var n = (int)Math.Min(chunk.Length, remaining);
        var read = fs.Read(chunk, 0, n);
        if (read <= 0) break;
        await response.OutputStream.WriteAsync(chunk, 0, read);
        remaining -= read;
        if (delayMs > 0) await Task.Delay(delayMs);
    }
    response.Close();
}

static (long start, long end, bool isRange) ParseRange(string? header, long length)
{
    if (string.IsNullOrEmpty(header)) return (0, length - 1, false);
    var m = Regex.Match(header, @"^bytes=(\d+)-(\d*)$");
    if (!m.Success) return (0, length - 1, false);
    var start = long.Parse(m.Groups[1].Value);
    var end = long.TryParse(m.Groups[2].Value, out var e) ? Math.Min(e, length - 1) : length - 1;
    return (start, end, start <= end);
}

internal sealed class CaptureMessage
{
    public string? Url { get; set; }
}
