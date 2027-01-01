using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using Gannet.Core.Networking;
using System.Windows.Threading;

namespace Gannet.Shell;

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
    string Stream = "", string DashVideoId = "", string DashAudioId = "", string DashTextId = "",
    IReadOnlyList<BrowserCookie>? BrowserCookies = null, string UserAgent = "",
    string StagedFilePath = "", long FileSize = 0, string Mime = "", string Source = "",
    string StreamBridgeUrl = "", string StreamId = "");

// A capture request: a single link (legacy: opens the File Info dialog) or a
// media-panel batch. AutoStart is true only when the panel explicitly
// confirmed the batch; otherwise the rows are held paused. Source is the
// connector-declared intake ("browser"/"link"/"action"/"panel", empty for a
// legacy connector that predates the field). BrowserStartedAt is the browser
// DownloadItem startTime, used to reject historical replays.
public sealed record CaptureRequest(IReadOnlyList<CaptureItem> Items, bool IsBatch, bool AutoStart = false,
    string Source = "", DateTimeOffset? BrowserStartedAt = null, long? BrowserDownloadId = null);

public sealed record CaptureStatusSnapshot(
    long TotalSpeedBytesPerSec,
    int ActiveCount,
    IReadOnlyDictionary<string, bool> Capabilities);

public sealed record CaptureSiteRuleResult(
    bool Ok,
    bool Blocked,
    string? ErrorCode = null);

// Browser-capture intake: the native messaging host (spawned by the browser)
// hands one versioned, length-prefixed envelope per connection to the running
// shell over a SID-scoped named pipe. The loop validates the envelope and URL
// schemes, acknowledges accepted work, and hands items to the UI dispatcher.
public sealed class CaptureService : IDisposable
{
    // TASK 0.6: test runs use a profile-specific pipe name so a test instance
    // never competes with (or leaks capture data into/from) a production one.
    public static string PipeName => Gannet.Core.Engine.ProfileRoot.TestModeEnabled
        ? CaptureIpcProtocol.CurrentPipeName + ".Test." + Convert.ToHexString(
              System.Security.Cryptography.SHA256.HashData(
                  System.Text.Encoding.UTF8.GetBytes(Gannet.Core.Engine.ProfileRoot.Root ?? "test")))[..12]
        : CaptureIpcProtocol.CurrentPipeName;
    private const int MaxItems = 64;
    // Browser-side senders (the NM host, and any external tool) emit camelCase
    // JSON; parse loosely so casing never silently drops a capture request.
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    // Replay gate. Connector 0.5.4+ labels a browser takeover and carries the
    // DownloadItem startTime, so a stale item can be rejected outright. Older
    // connectors send an unlabelled single capture, which is also how an
    // explicit link click arrives; those are buffered briefly and dropped as a
    // burst when the browser replays its whole download history. A real user
    // almost never starts more than three separate downloads in 1.5 s.
    private static readonly TimeSpan LegacyBurstWindow = TimeSpan.FromMilliseconds(1500);
    private const int LegacyBurstMax = 3;
    private static readonly TimeSpan LegacyRateWindow = TimeSpan.FromSeconds(15);
    private const int LegacyRateMax = 6;
    private static readonly TimeSpan LegacySuppression = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan BrowserCaptureMaxAge = TimeSpan.FromSeconds(120);
    private readonly object _legacySync = new();
    private readonly List<CaptureRequest> _legacyPending = new();
    private readonly List<DateTime> _legacyArrivals = new();
    private DateTime _legacySuppressedUntilUtc = DateTime.MinValue;
    private readonly Action<int>? _onReplaySuppressed;
    private readonly Func<CaptureRequest, Task> _onCapture;
    private readonly Dispatcher _dispatcher;
    private readonly CliCommandHandler? _onCli;
    private readonly Func<CaptureStatusSnapshot?>? _statusSnapshot;
    private readonly Func<string, bool, CaptureSiteRuleResult>? _siteRuleHandler;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;
    internal TimeSpan StatusSnapshotTimeout { get; set; } = TimeSpan.FromMilliseconds(800);
    internal TimeSpan SiteRuleTimeout { get; set; } = TimeSpan.FromMilliseconds(2000);
    public delegate void CliCommandHandler(
        string? url,
        string? savePath,
        string? fileName,
        bool silent,
        bool addToQueue,
        bool startQueue,
        bool exitOnComplete);

    private readonly Gannet.Core.Security.IEphemeralSessionHeaderStore _sessionHeaders;
    private readonly Gannet.Core.BrowserBridge.BrowserHeaderSanitizerAndHandoff _headerHandoff;
    private readonly Guid _sessionDownloadId = Guid.NewGuid();

    public Gannet.Core.Security.IEphemeralSessionHeaderStore SessionHeaders => _sessionHeaders;
    /// <summary>WP-M3b: the only cookie handoff path; no plaintext cache fallback exists.</summary>
    public Gannet.Core.BrowserBridge.BrowserHeaderSanitizerAndHandoff HeaderHandoff => _headerHandoff;

    public CaptureService(Dispatcher dispatcher, Func<CaptureRequest, Task> onCapture,
        CliCommandHandler? onCli = null, Action<int>? onReplaySuppressed = null,
        Gannet.Core.BrowserBridge.BrowserHeaderSanitizerAndHandoff? headerHandoff = null,
        Func<CaptureStatusSnapshot?>? statusSnapshot = null,
        Func<string, bool, CaptureSiteRuleResult>? siteRuleHandler = null)
    {
        _dispatcher = dispatcher;
        _onCapture = onCapture;
        _onCli = onCli;
        _onReplaySuppressed = onReplaySuppressed;
        _statusSnapshot = statusSnapshot;
        _siteRuleHandler = siteRuleHandler;
        // WP-M3b: never allow a plaintext cookie cache. Standalone/smoke hosts
        // get their own RAM-only store when no full composition root is supplied.
        _sessionHeaders = headerHandoff is null
            ? new Gannet.Core.Security.EphemeralSessionHeaderStore(TimeProvider.System)
            : headerHandoff.Headers;
        _headerHandoff = headerHandoff
            ?? new Gannet.Core.BrowserBridge.BrowserHeaderSanitizerAndHandoff(_sessionHeaders);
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
                server = CaptureIpcProtocol.CreateServer(PipeName);
                await server.WaitForConnectionAsync(ct);
                using (server)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromSeconds(3));
                    try
                    {
                        var frame = await CaptureIpcProtocol.ReadFrameAsync(server, timeout.Token);
                        if (frame is null) continue;
                        CaptureEnvelope envelope;
                        try
                        {
                            envelope = CaptureIpcProtocol.ParseEnvelope(frame);
                        }
                        catch (CaptureProtocolException ex)
                        {
                            await WriteResponseAsync(server, Guid.Empty, "Rejected", ex.ReasonCode, null, ct);
                            continue;
                        }

                        var (status, reason, payload) = await ProcessEnvelopeAsync(envelope, ct);
                        await WriteResponseAsync(server, envelope.MessageId, status, reason, payload, ct);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        await WriteResponseAsync(server, Guid.Empty, "Rejected", "ERR_TIMEOUT", null, ct);
                    }
                    catch (CaptureProtocolException ex)
                    {
                        await WriteResponseAsync(server, Guid.Empty, "Rejected", ex.ReasonCode, null, ct);
                    }
                    catch (IOException)
                    {
                    }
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

    private enum UiDispatchOutcome { Completed, TimedOut, Faulted, Cancelled }

    private async Task<(UiDispatchOutcome Outcome, T? Value)> InvokeOnUiAsync<T>(
        Func<T> func, TimeSpan timeout, CancellationToken ct)
    {
        if (_dispatcher.CheckAccess())
        {
            try { return (UiDispatchOutcome.Completed, func()); }
            catch { return (UiDispatchOutcome.Faulted, default); }
        }

        DispatcherOperation<T>? op = null;
        try
        {
            op = _dispatcher.InvokeAsync(func);
            var delayTask = Task.Delay(timeout, ct);
            var finished = await Task.WhenAny(op.Task, delayTask).ConfigureAwait(false);
            if (finished != op.Task)
            {
                try { op.Abort(); } catch { }
                if (ct.IsCancellationRequested) return (UiDispatchOutcome.Cancelled, default);
                return (UiDispatchOutcome.TimedOut, default);
            }
            return (UiDispatchOutcome.Completed, await op.Task.ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            try { op?.Abort(); } catch { }
            return (UiDispatchOutcome.Cancelled, default);
        }
        catch
        {
            return (UiDispatchOutcome.Faulted, default);
        }
    }

    internal async Task<(string Status, string? ReasonCode, JsonElement? Payload)> ProcessEnvelopeAsync(
        CaptureEnvelope envelope, CancellationToken ct = default)
    {
        if (envelope.Type == "GetStatus")
        {
            if (_statusSnapshot is null)
                return ("Accepted", null, null);

            var (outcome, snapshot) = await InvokeOnUiAsync(
                _statusSnapshot, StatusSnapshotTimeout, ct).ConfigureAwait(false);
            if (outcome != UiDispatchOutcome.Completed || snapshot is null)
                return ("Accepted", null, null);

            var capabilities = SanitizeCapabilities(snapshot.Capabilities);
            var statusPayload = JsonSerializer.SerializeToElement(new
            {
                totalSpeedBytesPerSec = Math.Max(0L, snapshot.TotalSpeedBytesPerSec),
                activeCount = Math.Max(0, snapshot.ActiveCount),
                capabilities
            });
            return ("Accepted", null, statusPayload);
        }

        if (envelope.Type == "SetSiteRule")
        {
            if (!TryParseSetSiteRulePayload(envelope.Payload, out var normalizedSite, out var normalizedRule))
                return ("Rejected", "ERR_INVALID_PAYLOAD", null);

            if (_siteRuleHandler is null)
                return ("Rejected", "ERR_UNSUPPORTED_MESSAGE_TYPE", null);

            var isBlock = normalizedRule == "block";
            var handler = _siteRuleHandler;
            var (outcome, result) = await InvokeOnUiAsync(
                () => handler(normalizedSite, isBlock), SiteRuleTimeout, ct).ConfigureAwait(false);

            if (outcome == UiDispatchOutcome.TimedOut)
                return ("Rejected", "ERR_SITE_RULE_TIMEOUT", null);
            if (outcome != UiDispatchOutcome.Completed || result is null)
                return ("Rejected", "ERR_SITE_RULE_FAILED", null);
            if (!result.Ok)
                return ("Rejected", !string.IsNullOrWhiteSpace(result.ErrorCode) ? result.ErrorCode : "ERR_SITE_RULE_FAILED", null);

            var siteRulePayload = JsonSerializer.SerializeToElement(new
            {
                site = normalizedSite,
                rule = normalizedRule,
                blocked = result.Blocked
            });
            return ("Accepted", null, siteRulePayload);
        }

        CaptureMessage? message = null;
        if (envelope.Type != "BatchCaptureRequest")
        {
            try
            {
                message = envelope.Payload.Deserialize<CaptureMessage>(JsonOpts);
            }
            catch (JsonException)
            {
                return ("Rejected", "ERR_INVALID_PAYLOAD", null);
            }
        }

        if (string.Equals(message?.Action, "show", StringComparison.OrdinalIgnoreCase)
            && envelope.Type == "Ping")
        {
            _ = _dispatcher.InvokeAsync(() =>
            {
                if (System.Windows.Application.Current.MainWindow is MainWindow window)
                    window.ShowFromTray();
            });
            return ("Accepted", null, null);
        }

        if (message is not null
            && string.Equals(message.Action, "cli", StringComparison.OrdinalIgnoreCase)
            && envelope.Type == "CaptureDownloadRequest")
        {
            var cli = message;
            _ = _dispatcher.InvokeAsync(() =>
            {
                if (_onCli is not null)
                {
                    _onCli(
                        cli.Url,
                        cli.SavePath,
                        cli.Name,
                        cli.Silent ?? false,
                        cli.AddToQueue ?? false,
                        cli.StartQueue ?? false,
                        cli.ExitOnComplete ?? false);
                }
                else if (System.Windows.Application.Current.MainWindow is MainWindow window)
                {
                    window.HandleCliCommand(
                        cli.Url,
                        cli.SavePath,
                        cli.Name,
                        cli.Silent ?? false,
                        cli.AddToQueue ?? false,
                        cli.StartQueue ?? false,
                        cli.ExitOnComplete ?? false);
                }
            });
            return ("Accepted", null, null);
        }

        if (envelope.Type == "Ping" && string.IsNullOrWhiteSpace(message?.Action)) return ("Accepted", null, null);
        if (envelope.Type == "CaptureSiteGrabRequest") return ("Rejected", "ERR_UNSUPPORTED_MESSAGE_TYPE", null);
        if (envelope.Type is not ("CaptureDownloadRequest" or "CaptureMediaStreamRequest" or "BatchCaptureRequest"))
            return ("Rejected", "ERR_UNKNOWN_MESSAGE_TYPE", null);

        if (!TryBuildEnvelopeRequest(envelope, out var request) || request is null)
            return ("Rejected", "ERR_INVALID_PAYLOAD", null);
        return Accept(request) ? ("Accepted", null, null) : ("Rejected", "ERR_CAPTURE_REJECTED", null);
    }

    private static Dictionary<string, bool> SanitizeCapabilities(IReadOnlyDictionary<string, bool>? raw)
    {
        var result = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (raw is null) return result;
        foreach (var entry in raw)
        {
            if (result.Count >= 32) break;
            var key = entry.Key;
            if (key is null || key.Length is 0 or > 64) continue;
            var valid = true;
            foreach (var ch in key)
            {
                if (!char.IsAsciiLetterOrDigit(ch))
                {
                    valid = false;
                    break;
                }
            }
            if (!valid) continue;
            result[key] = entry.Value;
        }
        return result;
    }

    private static bool TryParseSetSiteRulePayload(JsonElement payload, out string site, out string rule)
    {
        site = "";
        rule = "";
        if (payload.ValueKind != JsonValueKind.Object) return false;

        string? rawSite = null;
        string? rawRule = null;
        foreach (var prop in payload.EnumerateObject())
        {
            if (string.Equals(prop.Name, "site", StringComparison.Ordinal))
            {
                if (prop.Value.ValueKind != JsonValueKind.String || rawSite is not null) return false;
                rawSite = prop.Value.GetString();
            }
            else if (string.Equals(prop.Name, "rule", StringComparison.Ordinal))
            {
                if (prop.Value.ValueKind != JsonValueKind.String || rawRule is not null) return false;
                rawRule = prop.Value.GetString();
            }
            else
            {
                return false;
            }
        }

        if (rawSite is null || rawRule is null) return false;
        try
        {
            site = CaptureIpcProtocol.NormalizeSiteHost(rawSite);
            rule = CaptureIpcProtocol.NormalizeSiteRule(rawRule);
            return true;
        }
        catch (CaptureProtocolException)
        {
            return false;
        }
    }

    private bool TryBuildEnvelopeRequest(CaptureEnvelope envelope, out CaptureRequest? request)
    {
        request = null;
        CaptureMessage? message;
        try
        {
            if (envelope.Type == "BatchCaptureRequest")
            {
                var batch = envelope.Payload.Deserialize<List<CaptureMessage>>(JsonOpts)?
                    .OfType<CaptureMessage>().ToList();
                if (batch is not { Count: > 0 }) return false;
                message = new CaptureMessage
                {
                    Items = batch.SelectMany(ToItem).Take(MaxItems).ToList(),
                    AutoStart = batch.Any(item => item.AutoStart == true),
                    Source = batch.Select(item => item.Source).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)),
                    BrowserStartedAt = batch.Select(item => item.BrowserStartedAt).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)),
                    BrowserDownloadId = batch.Select(item => item.BrowserDownloadId).FirstOrDefault(value => value is > 0)
                };
            }
            else
            {
                message = envelope.Payload.Deserialize<CaptureMessage>(JsonOpts);
            }
        }
        catch (JsonException)
        {
            return false;
        }
        return message is not null && TryBuildRequest(message, out request);
    }

    private static IEnumerable<CaptureMessageItem> ToItem(CaptureMessage message)
    {
        if (message.Items is { Count: > 0 }) return message.Items;
        return
        [
            new CaptureMessageItem
            {
                Url = message.Url,
                Referrer = message.Referrer,
                Name = message.Name,
                Kind = message.Kind,
                Stream = message.Stream,
                DashVideoId = message.DashVideoId,
                DashAudioId = message.DashAudioId,
                DashTextId = message.DashTextId,
                UserAgent = message.UserAgent,
                Cookies = message.Cookies
            }
        ];
    }

    private static async Task WriteResponseAsync(NamedPipeServerStream server, Guid messageId,
        string status, string? reasonCode, JsonElement? payload, CancellationToken ct)
    {
        try
        {
            byte[] frame;
            try
            {
                frame = CaptureIpcProtocol.CreateResponse(messageId, status, reasonCode, payload);
            }
            catch (CaptureProtocolException)
            {
                frame = CaptureIpcProtocol.CreateResponse(messageId, status, reasonCode);
            }
            await CaptureIpcProtocol.WriteFrameAsync(server, frame, ct);
            await server.FlushAsync(ct);
        }
        catch (IOException)
        {
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    // A fresh browser takeover is acted on immediately; an explicit link or
    // action capture is always trusted; an unlabelled single capture is held
    // for one short window so a history replay can be recognised as a burst.
    private bool Accept(CaptureRequest request)
    {
        if (request.IsBatch)
        {
            Dispatch(request);
            return true;
        }
        if (request.Source == "whatsapp" || (request.Items.Count > 0 && !string.IsNullOrEmpty(request.Items[0].StagedFilePath)))
        {
            LogDecision("staged-accepted", request);
            Dispatch(request);
            return true;
        }
        if (request.Source.Length > 0 && request.Source != "browser")
        {
            LogDecision("explicit-accepted", request);
            Dispatch(request);
            return true;
        }
        if (request.Source == "browser")
        {
            var started = request.BrowserStartedAt;
            if (started is null || DateTimeOffset.UtcNow - started.Value > BrowserCaptureMaxAge)
            {
                LogDecision("browser-stale", request, started);
                return false;
            }
            LogDecision("browser-accepted", request, started);
            Dispatch(request);
            return true;
        }
        return BufferLegacy(request);
    }

    private bool BufferLegacy(CaptureRequest request)
    {
        var now = DateTime.UtcNow;
        int suppressed = 0;
        string reason = "";
        var startFlush = false;
        lock (_legacySync)
        {
            if (now < _legacySuppressedUntilUtc)
            {
                LogDecision("legacy-suppressed", request);
                return false;
            }
            _legacyArrivals.RemoveAll(arrival => now - arrival > LegacyRateWindow);
            _legacyArrivals.Add(now);
            _legacyPending.Add(request);
            if (_legacyPending.Count > LegacyBurstMax)
            {
                suppressed = _legacyPending.Count;
                reason = "burst";
            }
            else if (_legacyArrivals.Count > LegacyRateMax)
            {
                suppressed = _legacyPending.Count;
                reason = "rate";
            }
            if (suppressed > 0)
            {
                _legacyPending.Clear();
                _legacySuppressedUntilUtc = now + LegacySuppression;
                LogDecision($"legacy-replay-suppressed count={suppressed} reason={reason}", request);
            }
            else if (_legacyPending.Count == 1)
            {
                startFlush = true;
            }
        }
        if (suppressed > 0)
        {
            var dropped = suppressed;
            _ = _dispatcher.InvokeAsync(() => _onReplaySuppressed?.Invoke(dropped));
            return false;
        }
        if (startFlush) _ = FlushLegacyAsync();
        return true;
    }

    private async Task FlushLegacyAsync()
    {
        try { await Task.Delay(LegacyBurstWindow, _cts.Token); }
        catch (OperationCanceledException) { return; }
        List<CaptureRequest> batch;
        lock (_legacySync)
        {
            if (_legacyPending.Count == 0) return;
            if (DateTime.UtcNow < _legacySuppressedUntilUtc)
            {
                _legacyPending.Clear();
                return;
            }
            batch = new List<CaptureRequest>(_legacyPending);
            _legacyPending.Clear();
        }
        foreach (var request in batch)
        {
            LogDecision("legacy-accepted", request);
            Dispatch(request);
        }
    }

    private void Dispatch(CaptureRequest request)
    {
        // Fire-and-forget: the callback opens a modal dialog on the UI thread;
        // awaiting it here would block the listen loop (and refuse further
        // captures) until the dialog closes. The dispatcher serializes
        // overlapping captures anyway.
        _ = _dispatcher.InvokeAsync(() => _onCapture(request));
    }

    private static string NormalizeSource(string? raw)
    {
        var value = raw?.Trim().ToLowerInvariant() ?? "";
        if (value.Length is 0 or > 32) return "";
        foreach (var ch in value)
        {
            if (!char.IsLetterOrDigit(ch) && ch is not ('-' or '_')) return "";
        }
        return value;
    }

    private static DateTimeOffset? ParseBrowserStartedAt(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value)
            ? value
            : null;
    }

    // Support diagnostics for the replay gate. Host and file name only: the
    // full URL (which may carry a token) is never written here.
    private static void LogDecision(string outcome, CaptureRequest request, DateTimeOffset? started = null)
    {
        try
        {
            var host = "";
            var name = request.Items.Count > 0 ? request.Items[0].Name : "";
            if (request.Items.Count > 0
                && Uri.TryCreate(request.Items[0].Url, UriKind.Absolute, out var uri)) host = uri.Host;
            name = new string(name.Where(ch => !char.IsControl(ch)).ToArray());
            if (name.Length > 120) name = name[..120];
            var line = $"{DateTime.UtcNow:O} pid={Environment.ProcessId} {outcome}" +
                $" source={request.Source} host={host} name={name}" +
                (started is { } value ? $" started={value:O}" : "");
            ShellDiagnosticLog.Default.Append(
                Gannet.Core.Engine.ProfileRoot.CaptureGuardLog, line + Environment.NewLine);
        }
        catch
        {
            // Diagnostics must never break capture intake.
        }
    }

    private bool TryBuildRequest(CaptureMessage message, out CaptureRequest? request)
    {
        request = null;
        if (!string.IsNullOrWhiteSpace(message.StagedFilePath))
        {
            var targetFile = message.StagedFilePath;
            if (!File.Exists(targetFile))
            {
                for (var i = 0; i < 5; i++)
                {
                    Thread.Sleep(100);
                    if (File.Exists(targetFile)) break;
                }
            }
            if (File.Exists(targetFile))
            {
                var stagedSource = !string.IsNullOrWhiteSpace(message.Source) ? message.Source.Trim().ToLowerInvariant() : "browser";
                var defaultUrl = stagedSource switch
                {
                    "whatsapp" => "https://web.whatsapp.com/",
                    "telegram" => "https://web.telegram.org/",
                    _ => "https://browser.download/"
                };
                var cleanName = !string.IsNullOrWhiteSpace(message.Name)
                    ? message.Name.Trim()
                    : Path.GetFileName(targetFile);
                var stagedUrl = !string.IsNullOrWhiteSpace(message.Url) ? message.Url.Trim() : defaultUrl;
                var kind = !string.IsNullOrWhiteSpace(message.Kind) ? message.Kind.Trim().ToLowerInvariant() : "";
                var referrer = message.Referrer?.Trim() ?? defaultUrl;
                long fileSize = 0;
                try { fileSize = message.FileSize ?? new FileInfo(targetFile).Length; } catch { }
                var stagedItem = new CaptureItem(
                    stagedUrl,
                    referrer,
                    cleanName,
                    kind,
                    "", "", "", "",
                    null,
                    message.UserAgent ?? "",
                    targetFile,
                    fileSize,
                    message.Mime ?? "",
                    NormalizeSource(stagedSource));
                request = new CaptureRequest(new[] { stagedItem }, false, message.AutoStart ?? false,
                    NormalizeSource(stagedSource),
                    ParseBrowserStartedAt(message.BrowserStartedAt),
                    message.BrowserDownloadId is > 0 ? message.BrowserDownloadId : null);
                return true;
            }
        }

        var isBatch = message.Items is { Count: > 0 };
        var source = isBatch
            ? message.Items!
            : message.Url is { Length: > 0 } url
                ? [new CaptureMessageItem
                {
                    Url = url, Referrer = message.Referrer, Name = message.Name, Kind = message.Kind,
                    Stream = message.Stream, DashVideoId = message.DashVideoId, DashAudioId = message.DashAudioId,
                    DashTextId = message.DashTextId,
                    Cookies = message.Cookies, UserAgent = message.UserAgent,
                    FileSize = message.FileSize, Mime = message.Mime
                }]
                : [];
        var items = new List<CaptureItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in source.Take(MaxItems))
        {
            if (raw is null || raw.Url is not { Length: > 0 } candidate) continue;
            var text = candidate.Trim();
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)
                || uri.Scheme is not ("http" or "https")) continue;
            var absolute = uri.AbsoluteUri;
            var stream = raw.Stream?.Trim().ToLowerInvariant() is "hls" or "dash" or "youtube" or "ytdl"
                ? raw.Stream!.Trim().ToLowerInvariant()
                : "";
            var dashVideoId = stream is "dash" or "youtube" or "ytdl" ? raw.DashVideoId?.Trim() ?? "" : "";
            var dashAudioId = stream is "dash" or "hls" ? raw.DashAudioId?.Trim() ?? "" : "";
            var dashTextId = stream == "dash" ? raw.DashTextId?.Trim() ?? "" : "";
            if (!seen.Add($"{absolute}\n{dashVideoId}\n{dashAudioId}\n{dashTextId}")) continue;
            var referrer = raw.Referrer?.Trim() ?? "";
            if (referrer.Length > 0
                && (!Uri.TryCreate(referrer, UriKind.Absolute, out var referrerUri)
                    || referrerUri.Scheme is not ("http" or "https"))) referrer = "";
            var cookies = SanitizeCookies(raw.Cookies ?? message.Cookies);
            if (cookies.Count > 0 && Uri.TryCreate(absolute, UriKind.Absolute, out var captureOrigin))
            {
                // WP-M3b: RAM-only origin-bound handoff. The legacy plaintext
                // BrowserCookieStore cache is intentionally never written.
                var rawHeaders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["Cookie"] = string.Join("; ", cookies.Select(c => $"{c.Name}={c.Value}"))
                };
                if (!string.IsNullOrWhiteSpace(referrer)) rawHeaders["Referer"] = referrer;
                _ = _headerHandoff.Sanitize(_sessionDownloadId, captureOrigin, rawHeaders);
            }
            var userAgent = SanitizeUserAgent(raw.UserAgent ?? message.UserAgent);
            var itemFileSize = raw.FileSize ?? message.FileSize ?? 0;
            var itemMime = raw.Mime ?? message.Mime ?? "";
            var itemSource = NormalizeSource(message.Source);
            items.Add(new CaptureItem(absolute, referrer,
                raw.Name?.Trim() ?? "", raw.Kind?.Trim().ToLowerInvariant() ?? "",
                stream, dashVideoId, dashAudioId, dashTextId,
                cookies.Count > 0 ? cookies : null, userAgent,
                "", itemFileSize, itemMime, itemSource));
        }
        if (items.Count == 0) return false;
        request = new CaptureRequest(items, isBatch, message.AutoStart ?? false,
            NormalizeSource(message.Source),
            ParseBrowserStartedAt(message.BrowserStartedAt),
            message.BrowserDownloadId is > 0 ? message.BrowserDownloadId : null);
        return true;
    }

    private static List<BrowserCookie> SanitizeCookies(IEnumerable<CaptureMessageCookie>? raw)
    {
        var result = new List<BrowserCookie>();
        if (raw is null) return result;
        var total = 0;
        foreach (var cookie in raw)
        {
            if (cookie is null) continue;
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
        public string? DashTextId { get; set; }
        public string? UserAgent { get; set; }
        public string? SavePath { get; set; }
        public bool? Silent { get; set; }
        public bool? AddToQueue { get; set; }
        public bool? StartQueue { get; set; }
        public bool? ExitOnComplete { get; set; }
        public bool? AutoStart { get; set; }
        public string? Source { get; set; }
        public string? BrowserStartedAt { get; set; }
        public long? BrowserDownloadId { get; set; }
        public string? StagedFilePath { get; set; }
        public long? FileSize { get; set; }
        public string? Mime { get; set; }
        public string? Type { get; set; }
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
        public string? DashTextId { get; set; }
        public string? UserAgent { get; set; }
        public string? SavePath { get; set; }
        public bool? Silent { get; set; }
        public bool? AddToQueue { get; set; }
        public bool? StartQueue { get; set; }
        public bool? ExitOnComplete { get; set; }
        public string? StagedFilePath { get; set; }
        public long? FileSize { get; set; }
        public string? Mime { get; set; }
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
