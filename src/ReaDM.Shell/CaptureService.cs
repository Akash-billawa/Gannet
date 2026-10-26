using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using System.Windows.Threading;

namespace ReaDM.Shell;

// Browser cookie relayed with a capture. Carrying the cookie fields (rather
// than only a Cookie header string) lets the shell add each cookie to the
// engine's CookieContainer with the right domain/path/security scope.
public sealed class BrowserCookie
{
    public string Name { get; set; } = "";
    public string Value { get; set; } = "";
    public string Domain { get; set; } = "";
    public string Path { get; set; } = "/";
    public bool Secure { get; set; }
    public bool HttpOnly { get; set; }
    public double? ExpirationDate { get; set; }
}

// One media candidate captured from the browser panel or a page-level link.
// Stream is "hls"/"dash" for network-detected segmented media and "" for a
// plain file. DASH quality rows share the MPD URL and carry the chosen
// representation ids so they remain distinct through the pipe.
public sealed record CaptureItem(string Url, string Referrer, string Name, string Kind,
    string Stream = "", string DashVideoId = "", string DashAudioId = "",
    IReadOnlyList<BrowserCookie>? BrowserCookies = null, string UserAgent = "");

// A capture request: a single link (legacy: opens the File Info dialog) or a
// media-panel batch. AutoStart is true only when the panel explicitly
// confirmed the batch; otherwise the rows are held paused.
public sealed record CaptureRequest(IReadOnlyList<CaptureItem> Items, bool IsBatch, bool AutoStart = false);

// Browser-capture intake: the native messaging host (spawned by the browser)
// hands capture requests to the running shell over a named pipe. One request
// per connection: either {"url": "..."} (legacy link capture) or
// {"items": [{"url", "referrer", "name", "kind"}, ...]} (media panel). The
// loop validates schemes and hands valid items to the callback on the UI
// dispatcher. Any failure just drops the connection and keeps listening.
public sealed class CaptureService : IDisposable
{
    public const string PipeName = "ReaDM.Capture";
    private const int MaxItems = 64;
    // Browser-side senders (the NM host, and any external tool) emit camelCase
    // JSON; parse loosely so casing never silently drops a capture request.
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };
    public delegate void CliCommandHandler(
        string? url,
        string? savePath,
        string? fileName,
        bool silent,
        bool addToQueue,
        bool startQueue,
        bool exitOnComplete);

    private readonly Dispatcher _dispatcher;
    private readonly Func<CaptureRequest, Task> _onCapture;
    private readonly CliCommandHandler? _onCli;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public CaptureService(Dispatcher dispatcher, Func<CaptureRequest, Task> onCapture, CliCommandHandler? onCli = null)
    {
        _dispatcher = dispatcher;
        _onCapture = onCapture;
        _onCli = onCli;
    }

    public void Start()
    {
        _loop ??= Task.Run(() => ListenLoopAsync(_cts.Token));
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(PipeName, PipeDirection.In,
                    maxNumberOfServerInstances: 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(ct);
                using (server)
                {
                    using var reader = new StreamReader(server);
                    var line = await reader.ReadLineAsync(ct);
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var message = JsonSerializer.Deserialize<CaptureMessage>(line, JsonOpts);
                    if (message is null) continue;
                    if (string.Equals(message.Action, "show", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = _dispatcher.InvokeAsync(() =>
                        {
                            if (System.Windows.Application.Current.MainWindow is MainWindow window)
                            {
                                window.ShowFromTray();
                            }
                        });
                        continue;
                    }
                    if (string.Equals(message.Action, "cli", StringComparison.OrdinalIgnoreCase))
                    {
                        _ = _dispatcher.InvokeAsync(() =>
                        {
                            if (_onCli is not null)
                            {
                                _onCli(
                                    message.Url,
                                    message.SavePath,
                                    message.Name,
                                    message.Silent ?? false,
                                    message.AddToQueue ?? false,
                                    message.StartQueue ?? false,
                                    message.ExitOnComplete ?? false);
                            }
                            else if (System.Windows.Application.Current.MainWindow is MainWindow window)
                            {
                                window.HandleCliCommand(
                                    message.Url,
                                    message.SavePath,
                                    message.Name,
                                    message.Silent ?? false,
                                    message.AddToQueue ?? false,
                                    message.StartQueue ?? false,
                                    message.ExitOnComplete ?? false);
                            }
                        });
                        continue;
                    }
                    if (!TryBuildRequest(message, out var request) || request is null) continue;
                    // Fire-and-forget: the callback opens a modal dialog on the
                    // UI thread; awaiting it here would block the listen loop
                    // (and refuse further captures) until the dialog closes.
                    // The dispatcher serializes overlapping captures anyway.
                    _ = _dispatcher.InvokeAsync(() => _onCapture(request));
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                // Bad client, pipe broken, or a dispatcher hiccup: restart the
                // listener after a short cooldown so a flood of bad input
                // cannot spin the loop hot.
                try { await Task.Delay(250, ct); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private static bool TryBuildRequest(CaptureMessage message, out CaptureRequest? request)
    {
        request = null;
        var isBatch = message.Items is { Count: > 0 };
        var source = isBatch
            ? message.Items!
            : message.Url is { Length: > 0 } url
                ? [new CaptureMessageItem
                {
                    Url = url, Referrer = message.Referrer, Name = message.Name, Kind = message.Kind,
                    Stream = message.Stream, DashVideoId = message.DashVideoId, DashAudioId = message.DashAudioId,
                    Cookies = message.Cookies, UserAgent = message.UserAgent
                }]
                : [];
        var items = new List<CaptureItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in source.Take(MaxItems))
        {
            if (raw.Url is not { Length: > 0 } candidate) continue;
            var text = candidate.Trim();
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")) continue;
            var absolute = uri.AbsoluteUri;
            var stream = raw.Stream?.Trim().ToLowerInvariant() is "hls" or "dash" or "youtube" or "ytdl"
                ? raw.Stream!.Trim().ToLowerInvariant()
                : "";
            var dashVideoId = stream is "dash" or "youtube" or "ytdl" ? raw.DashVideoId?.Trim() ?? "" : "";
            var dashAudioId = stream is "dash" or "hls" ? raw.DashAudioId?.Trim() ?? "" : "";
            if (!seen.Add($"{absolute}\n{dashVideoId}\n{dashAudioId}")) continue;
            var referrer = raw.Referrer?.Trim() ?? "";
            if (referrer.Length > 0
                && (!Uri.TryCreate(referrer, UriKind.Absolute, out var referrerUri)
                    || referrerUri.Scheme is not ("http" or "https"))) referrer = "";
            var cookies = SanitizeCookies(raw.Cookies ?? message.Cookies);
            var userAgent = SanitizeUserAgent(raw.UserAgent ?? message.UserAgent);
            items.Add(new CaptureItem(absolute, referrer,
                raw.Name?.Trim() ?? "", raw.Kind?.Trim().ToLowerInvariant() ?? "",
                stream, dashVideoId, dashAudioId,
                cookies.Count > 0 ? cookies : null, userAgent));
        }
        if (items.Count == 0) return false;
        request = new CaptureRequest(items, isBatch, message.AutoStart ?? false);
        return true;
    }

    private static List<BrowserCookie> SanitizeCookies(IEnumerable<CaptureMessageCookie>? raw)
    {
        var result = new List<BrowserCookie>();
        if (raw is null) return result;
        var total = 0;
        foreach (var cookie in raw)
        {
            if (result.Count >= 64 || total >= 64 * 1024) break;
            var name = cookie.Name?.Trim() ?? "";
            var value = cookie.Value ?? "";
            if (name.Length is 0 or > 256 || value.Length > 4096) continue;
            if (name.Any(char.IsControl) || value.Any(ch => ch is '\r' or '\n')) continue;
            var domain = cookie.Domain?.Trim() ?? "";
            if (domain.Length > 255 || domain.Any(char.IsControl)) continue;
            var path = cookie.Path?.Trim() ?? "/";
            if (path.Length == 0) path = "/";
            if (path.Length > 1024 || path.Any(char.IsControl) || !path.StartsWith('/')) continue;
            double? expires = cookie.ExpirationDate is > 0 and < 4102444800
                ? cookie.ExpirationDate
                : null;
            result.Add(new BrowserCookie
            {
                Name = name,
                Value = value,
                Domain = domain,
                Path = path,
                Secure = cookie.Secure,
                HttpOnly = cookie.HttpOnly,
                ExpirationDate = expires
            });
            total += name.Length + value.Length + domain.Length + path.Length;
        }
        return result;
    }

    private static string SanitizeUserAgent(string? raw)
    {
        var value = raw?.Trim() ?? "";
        if (value.Length == 0) return "";
        if (value.Length > 512 || value.Any(char.IsControl)) return "";
        return value;
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _loop?.Wait(TimeSpan.FromSeconds(2)); } catch { }
        _cts.Dispose();
    }

    private sealed class CaptureMessage
    {
        public string? Action { get; set; }
        public string? Url { get; set; }
        public string? Referrer { get; set; }
        public string? Name { get; set; }
        public string? Kind { get; set; }
        public string? Stream { get; set; }
        public string? DashVideoId { get; set; }
        public string? DashAudioId { get; set; }
        public string? UserAgent { get; set; }
        public string? SavePath { get; set; }
        public bool? Silent { get; set; }
        public bool? AddToQueue { get; set; }
        public bool? StartQueue { get; set; }
        public bool? ExitOnComplete { get; set; }
        public bool? AutoStart { get; set; }
        public List<CaptureMessageCookie>? Cookies { get; set; }
        public List<CaptureMessageItem>? Items { get; set; }
    }

    private sealed class CaptureMessageItem
    {
        public string? Url { get; set; }
        public string? Referrer { get; set; }
        public string? Name { get; set; }
        public string? Kind { get; set; }
        public string? Stream { get; set; }
        public string? DashVideoId { get; set; }
        public string? DashAudioId { get; set; }
        public string? UserAgent { get; set; }
        public string? SavePath { get; set; }
        public bool? Silent { get; set; }
        public bool? AddToQueue { get; set; }
        public bool? StartQueue { get; set; }
        public bool? ExitOnComplete { get; set; }
        public List<CaptureMessageCookie>? Cookies { get; set; }
    }

    private sealed class CaptureMessageCookie
    {
        public string? Name { get; set; }
        public string? Value { get; set; }
        public string? Domain { get; set; }
        public string? Path { get; set; }
        public bool Secure { get; set; }
        public bool HttpOnly { get; set; }
        public double? ExpirationDate { get; set; }
    }
}
