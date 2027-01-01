// Gannet native messaging host: the browser launches this process and speaks
// the native-messaging stdio protocol - each message is 4-byte little-endian
// length + UTF-8 JSON. Every capture request {"url": ...} (legacy link capture)
// or {"items": [...]} (media panel batch) is forwarded to the running Gannet
// shell over its SID-scoped Gannet.Capture named pipe, and the result is acked back to the
// browser in the same framing. Chrome passes the extension origin as argv[1]
// (and the parent window handle as argv[2] on Windows); neither is needed.
using System.Globalization;
using System.IO.Pipes;
using System.Net;
using System.Text;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.Networking;
using Gannet.Core.Processes;
using Gannet.Core.Security;

// WP-M6 / REQ-SEC-013: lock the DLL search order before any optional DLL is
// loaded or a native-messaging frame is handled. Kept allocation-free so the
// host keeps its < 80 ms cold-start profile.
ProcessHardening.ApplySafeDllSearchOrder();
SafeChildWorkingDirectory.EnsureCurrentDirectoryOutsideInstallRoot();

var caller = args.FirstOrDefault();
var idsText = ReadExtensionIdsFile();
var processPath = Environment.ProcessPath;
var host = NativeMessagingHost.Load(
    string.IsNullOrWhiteSpace(processPath) ? "Gannet.Host.exe" : processPath,
    idsText);
var decision = NativeMessagingOriginPolicy.Evaluate(
    caller,
    host.ChromiumAllowedOrigins,
    host.FirefoxExtensionIds);
if (!decision.Allowed)
{
    Console.Error.WriteLine("com.gannet.host: rejected native-messaging caller origin");
    return 87;
}

using var stdin = Console.OpenStandardInput();
using var stdout = Console.OpenStandardOutput();
var sourceBrowser = decision.Kind switch
{
    NativeCallerKind.Chromium => "chromium",
    NativeCallerKind.Firefox => "firefox",
    _ => "native"
};

while (true)
{
    byte[]? message;
    try
    {
        message = await ReadMessageAsync(stdin);
    }
    catch (CaptureProtocolException ex)
    {
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(
            new HostReply { Ok = false, Error = ex.ReasonCode }, NmJson.CamelCase));
        break;
    }
    if (message is null) break; // stdin closed: browser shut us down

    NmCapture? parsed;
    try
    {
        parsed = ParseNativeRequest(message);
    }
    catch (CaptureProtocolException ex)
    {
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(
            new HostReply { Ok = false, Error = ex.ReasonCode }, NmJson.CamelCase));
        continue;
    }
    catch (JsonException)
    {
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(
            new HostReply { Ok = false, Error = "ERR_INVALID_ENVELOPE" }, NmJson.CamelCase));
        continue;
    }

    // Connector policy refresh: the extension asks the host for the current
    // Options -> File types rules. The host reads the shell's settings.json
    // directly, so a settings change applies without restarting the browser.
    if (string.Equals(parsed?.Type, "gannet-config", StringComparison.OrdinalIgnoreCase))
    {
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(
            LoadCaptureConfig(), NmJson.CamelCase));
        continue;
    }

    // Pre-download measurement for the media panel. This never forwards a capture:
    // it reads the manifest and probes segment headers so the panel can show the
    // size that will actually be downloaded instead of the manifest's peak bitrate.
    if (string.Equals(parsed?.Type, "gannet-measure", StringComparison.OrdinalIgnoreCase))
    {
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(
            await MeasureStreamAsync(parsed), NmJson.CamelCase));
        continue;
    }

    // Staged browser download (e.g. decrypted media from WhatsApp Web).
    // The browser has already downloaded the in-memory blob to disk in .gannet_staging.
    // Forward the staged metadata directly to the shell.
    if (string.Equals(parsed?.Type, "gannet-staged", StringComparison.OrdinalIgnoreCase))
    {
        var stagedForwarded = await ForwardStagedToShellAsync(parsed, sourceBrowser);
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(new HostReply
        {
            Ok = stagedForwarded,
            Count = stagedForwarded ? 1 : 0,
            Error = stagedForwarded ? null : "Gannet is not running (or its capture pipe is busy)"
        }, NmJson.CamelCase));
        continue;
    }

    if (string.Equals(parsed?.Type, "gannet-stream-open", StringComparison.OrdinalIgnoreCase))
    {
        var streamReply = await OpenBrowserStreamAsync(parsed, sourceBrowser);
        streamReply.ReqId = parsed?.ReqId;
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(streamReply, NmJson.CamelCase));
        continue;
    }

    if (string.Equals(parsed?.Type, "gannet-stream-chunk", StringComparison.OrdinalIgnoreCase))
    {
        var chunkReply = await PushBrowserStreamChunkAsync(parsed);
        chunkReply.ReqId = parsed?.ReqId;
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(chunkReply, NmJson.CamelCase));
        continue;
    }

    if (string.Equals(parsed?.Type, "gannet-stream-finish", StringComparison.OrdinalIgnoreCase))
    {
        var finishReply = await FinishBrowserStreamAsync(parsed);
        finishReply.ReqId = parsed?.ReqId;
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(finishReply, NmJson.CamelCase));
        continue;
    }

    if (string.Equals(parsed?.Type, "gannet-stream-cancel", StringComparison.OrdinalIgnoreCase))
    {
        var cancelReply = await CancelBrowserStreamAsync(parsed);
        cancelReply.ReqId = parsed?.ReqId;
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(cancelReply, NmJson.CamelCase));
        continue;
    }

    if (string.Equals(parsed?.Type, "gannet-status", StringComparison.OrdinalIgnoreCase))
    {
        var statusEnvelope = CaptureIpcProtocol.CreateEnvelope("GetStatus", sourceBrowser, new { });
        var response = await TrySendShellPipeOnceForResponseAsync(statusEnvelope, 400, 600);
        if (response is not null && response.InReplyTo != statusEnvelope.MessageId)
        {
            response = null;
        }
        var statusReply = new HostReply
        {
            ReqId = parsed?.ReqId,
            Ok = true,
            Connected = response is not null,
            Error = response is not null ? null : "Gannet desktop app is not running"
        };
        if (response?.Payload is { ValueKind: JsonValueKind.Object } statusPayload)
        {
            try
            {
                if (statusPayload.TryGetProperty("totalSpeedBytesPerSec", out var speedEl)
                    && speedEl.ValueKind == JsonValueKind.Number
                    && speedEl.TryGetInt64(out var speedVal)
                    && speedVal >= 0)
                {
                    statusReply.TotalSpeedBytesPerSec = speedVal;
                }
                if (statusPayload.TryGetProperty("activeCount", out var activeEl)
                    && activeEl.ValueKind == JsonValueKind.Number
                    && activeEl.TryGetInt32(out var activeVal)
                    && activeVal >= 0)
                {
                    statusReply.ActiveCount = activeVal;
                }
                if (statusPayload.TryGetProperty("capabilities", out var capsEl)
                    && capsEl.ValueKind == JsonValueKind.Object)
                {
                    var caps = new Dictionary<string, bool>(StringComparer.Ordinal);
                    foreach (var prop in capsEl.EnumerateObject())
                    {
                        if (caps.Count >= 32) break;
                        if (prop.Name.Length is 0 or > 64) continue;
                        if (!prop.Name.All(char.IsAsciiLetterOrDigit)) continue;
                        if (prop.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) continue;
                        caps[prop.Name] = prop.Value.GetBoolean();
                    }
                    statusReply.Capabilities = caps;
                }
            }
            catch
            {
                statusReply.TotalSpeedBytesPerSec = null;
                statusReply.ActiveCount = null;
                statusReply.Capabilities = null;
            }
        }
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(statusReply, NmJson.CamelCase));
        continue;
    }

    if (string.Equals(parsed?.Type, "gannet-site-rule", StringComparison.OrdinalIgnoreCase))
    {
        string normalizedSite;
        string normalizedRule;
        try
        {
            normalizedSite = CaptureIpcProtocol.NormalizeSiteHost(parsed?.Site);
            normalizedRule = CaptureIpcProtocol.NormalizeSiteRule(parsed?.Rule);
        }
        catch (CaptureProtocolException)
        {
            await WriteMessageAsync(stdout, JsonSerializer.Serialize(new HostReply
            {
                ReqId = parsed?.ReqId,
                Ok = false,
                Error = "ERR_INVALID_PAYLOAD"
            }, NmJson.CamelCase));
            continue;
        }

        var siteRuleEnvelope = CaptureIpcProtocol.CreateEnvelope(
            "SetSiteRule",
            sourceBrowser,
            new { site = normalizedSite, rule = normalizedRule });
        var response = await TrySendShellPipeOnceForResponseAsync(siteRuleEnvelope, 600, 1200);
        HostReply siteRuleReply;
        if (response is null || response.InReplyTo != siteRuleEnvelope.MessageId)
        {
            siteRuleReply = new HostReply
            {
                ReqId = parsed?.ReqId,
                Ok = false,
                Connected = false,
                Error = "Gannet desktop app is not running"
            };
        }
        else if (response.Status == "Rejected")
        {
            var err = response.ReasonCode is "ERR_UNKNOWN_MESSAGE_TYPE" or "ERR_UNSUPPORTED_MESSAGE_TYPE"
                ? "ERR_UNSUPPORTED_MESSAGE_TYPE"
                : (!string.IsNullOrWhiteSpace(response.ReasonCode) ? response.ReasonCode : "ERR_SITE_RULE_FAILED");
            siteRuleReply = new HostReply
            {
                ReqId = parsed?.ReqId,
                Ok = false,
                Connected = true,
                Error = err
            };
        }
        else if (response.Status == "Accepted"
            && response.Payload is { ValueKind: JsonValueKind.Object } siteRulePayload
            && siteRulePayload.TryGetProperty("blocked", out var blockedEl)
            && blockedEl.ValueKind is JsonValueKind.True or JsonValueKind.False
            && (!siteRulePayload.TryGetProperty("site", out var siteEl) || siteEl.ValueKind == JsonValueKind.String)
            && (!siteRulePayload.TryGetProperty("rule", out var ruleEl) || ruleEl.ValueKind == JsonValueKind.String))
        {
            siteRuleReply = new HostReply
            {
                ReqId = parsed?.ReqId,
                Ok = true,
                Connected = true,
                Site = normalizedSite,
                Rule = normalizedRule,
                Blocked = blockedEl.GetBoolean()
            };
        }
        else if (response.Status == "Accepted")
        {
            siteRuleReply = new HostReply
            {
                ReqId = parsed?.ReqId,
                Ok = false,
                Connected = true,
                Error = "ERR_INVALID_RESPONSE"
            };
        }
        else
        {
            siteRuleReply = new HostReply
            {
                ReqId = parsed?.ReqId,
                Ok = false,
                Connected = true,
                Error = !string.IsNullOrWhiteSpace(response.ReasonCode) ? response.ReasonCode : "ERR_SITE_RULE_FAILED"
            };
        }
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(siteRuleReply, NmJson.CamelCase));
        continue;
    }

    if (string.Equals(parsed?.Type, "gannet-show", StringComparison.OrdinalIgnoreCase))
    {
        var showEnvelope = CaptureIpcProtocol.CreateEnvelope("Ping", sourceBrowser, new { action = "show" });
        var shown = await SendToShellPipeAsync(showEnvelope);
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(new HostReply
        {
            Ok = shown,
            Connected = shown,
            Error = shown ? null : "Gannet is not running (or its capture pipe is busy)"
        }, NmJson.CamelCase));
        continue;
    }

    if (string.Equals(parsed?.Type, "hello", StringComparison.Ordinal))
    {
        if (NativeMessagingHost.TryParseExtensionHello(message, out var extensionId, out var version))
        {
            NativeMessagingHost.RecordExtensionConnection(
                NativeMessagingHost.DefaultDataRoot,
                extensionId,
                version,
                DateTime.UtcNow);
            await WriteMessageAsync(stdout, JsonSerializer.Serialize(new HostReply
            {
                Ok = true,
                ReqId = parsed?.ReqId
            }, NmJson.CamelCase));
        }
        continue;
    }

    if (!string.IsNullOrWhiteSpace(parsed?.Type))
    {
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(
            new HostReply { Ok = false, Error = "ERR_UNKNOWN_MESSAGE_TYPE" }, NmJson.CamelCase));
        continue;
    }

    var items = BuildItems(parsed);
    if (items.Count == 0)
    {
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(
            new HostReply { Ok = false, Error = "missing or non-http(s) url" }, NmJson.CamelCase));
        continue;
    }

    var isBatch = parsed?.Items is { Count: > 0 };
    var forwarded = await ForwardToShellAsync(items, isBatch, parsed?.AutoStart == true, sourceBrowser);
    await WriteMessageAsync(stdout, JsonSerializer.Serialize(new HostReply
    {
        Ok = forwarded,
        Count = forwarded ? items.Count : 0,
        Error = forwarded ? null : "Gannet is not running (or its capture pipe is busy)"
    }, NmJson.CamelCase));
}

return 0;

static string? ReadExtensionIdsFile()
{
    try
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Gannet",
            "extension-ids.json");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }
    catch
    {
        return null;
    }
}

static NmCapture? ParseNativeRequest(byte[] frame)
{
    using var document = JsonDocument.Parse(frame, new JsonDocumentOptions { MaxDepth = 64 });
    var root = document.RootElement;
    if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Native request must be an object.");
    if (!root.TryGetProperty("protocolVersion", out _))
        return root.Deserialize<NmCapture>(NmJson.Insensitive) ?? throw new JsonException("Native request is null.");

    var envelope = CaptureIpcProtocol.ParseEnvelope(frame);
    return envelope.Type switch
    {
        "CaptureDownloadRequest" or "CaptureMediaStreamRequest" =>
            envelope.Payload.Deserialize<NmCapture>(NmJson.Insensitive)
            ?? throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Capture payload is null."),
        "BatchCaptureRequest" => ParseBatchEnvelope(envelope),
        _ => throw new CaptureProtocolException("ERR_UNKNOWN_MESSAGE_TYPE", "This native message type is not supported.")
    };
}

static NmCapture ParseBatchEnvelope(CaptureEnvelope envelope)
{
    var items = envelope.Payload.Deserialize<List<NmItem>>(NmJson.Insensitive);
    if (items is not { Count: > 0 })
        throw new CaptureProtocolException("ERR_INVALID_PAYLOAD", "Batch payload must contain capture items.");
    return new NmCapture
    {
        Items = items,
        AutoStart = items.Any(item => item?.AutoStart == true),
        Source = items.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item?.Source))?.Source
    };
}

// The browser may send one legacy URL or a media-panel item list; normalize to
// absolute http(s) items, dedupe by URL, and cap so a hostile page cannot
// flood the shell with one message.
static List<CaptureItemMessage> BuildItems(NmCapture? message)
{
    var result = new List<CaptureItemMessage>();
    if (message is null) return result;
    var raw = message.Items is { Count: > 0 }
        ? message.Items
        : message.Url is { Length: > 0 } url
            ? [new NmItem
            {
                Url = url, Referrer = message.Referrer, Name = message.Name, Kind = message.Kind,
                Stream = message.Stream, DashVideoId = message.DashVideoId, DashAudioId = message.DashAudioId,
                DashTextId = message.DashTextId,
                FileSize = message.FileSize, Mime = message.Mime,
                Cookies = message.Cookies, UserAgent = message.UserAgent
            }]
            : [];
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var item in raw.Take(64))
    {
        if (item is null || item.Url is not { Length: > 0 } candidate) continue;
        if (!Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")) continue;
        var absolute = uri.AbsoluteUri;
        var stream = item.Stream?.Trim().ToLowerInvariant() is "hls" or "dash" or "youtube" or "ytdl" or "mega" or "mega-zip"
            ? item.Stream!.Trim().ToLowerInvariant()
            : "";
        var dashVideoId = stream is "dash" or "youtube" or "ytdl" ? item.DashVideoId?.Trim() ?? "" : "";
        var dashAudioId = stream is "dash" or "hls" ? item.DashAudioId?.Trim() ?? "" : "";
        var dashTextId = stream == "dash" ? item.DashTextId?.Trim() ?? "" : "";
        if (!seen.Add($"{absolute}\n{dashVideoId}\n{dashAudioId}\n{dashTextId}")) continue;
        var referrer = item.Referrer?.Trim() ?? "";
        if (referrer.Length > 0
            && (!Uri.TryCreate(referrer, UriKind.Absolute, out var refUri)
                || refUri.Scheme is not ("http" or "https"))) referrer = "";
        result.Add(new CaptureItemMessage
        {
            Url = absolute,
            Referrer = referrer,
            Name = item.Name?.Trim() ?? "",
            Kind = item.Kind?.Trim().ToLowerInvariant() ?? "",
            Stream = stream,
            DashVideoId = dashVideoId,
            DashAudioId = dashAudioId,
            DashTextId = dashTextId,
            Source = NormalizeSource(item.Source ?? message.Source),
            BrowserStartedAt = SanitizeStartedAt(item.BrowserStartedAt ?? message.BrowserStartedAt),
            BrowserDownloadId = item.BrowserDownloadId is > 0 ? item.BrowserDownloadId
                : message.BrowserDownloadId is > 0 ? message.BrowserDownloadId : null,
            FileSize = item.FileSize ?? message.FileSize,
            Mime = item.Mime ?? message.Mime,
            Cookies = SanitizeCookies(item.Cookies ?? message.Cookies),
            UserAgent = SanitizeUserAgent(item.UserAgent ?? message.UserAgent)
        });
    }
    return result;
}

static List<NmCookie> SanitizeCookies(IEnumerable<NmCookie>? raw)
{
    var result = new List<NmCookie>();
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
        result.Add(new NmCookie
        {
            Name = name,
            Value = value,
            Domain = domain,
            Path = path,
            Secure = cookie.Secure,
            HttpOnly = cookie.HttpOnly,
            ExpirationDate = cookie.ExpirationDate is > 0 and < 4102444800 ? cookie.ExpirationDate : null
        });
        total += name.Length + value.Length + domain.Length + path.Length;
    }
    return result;
}

static string SanitizeUserAgent(string? raw)
{
    var value = raw?.Trim() ?? "";
    if (value.Length == 0) return "";
    if (value.Length > 512 || value.Any(char.IsControl)) return "";
    return value;
}

// Connector-declared intake. Empty means a pre-0.5.4 connector; the shell
// falls back to its burst gate for those.
static string NormalizeSource(string? raw)
{
    var value = raw?.Trim().ToLowerInvariant() ?? "";
    if (value.Length is 0 or > 32) return "";
    foreach (var ch in value)
    {
        if (!char.IsLetterOrDigit(ch) && ch is not ('-' or '_')) return "";
    }
    return value;
}

// Browser DownloadItem.startTime. Parsed here so the shell only ever sees a
// canonical UTC round-trip value (or null when the connector sent nonsense).
static string? SanitizeStartedAt(string? raw)
{
    if (string.IsNullOrWhiteSpace(raw) || raw.Length > 64) return null;
    return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture,
        DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var value)
        ? value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)
        : null;
}

// Null fileTypes means "no explicit list in settings.json"; the connector then
// keeps its built-in defaults. An empty array is authoritative and disables
// automatic file-type capture, which is a valid user choice.
static CaptureConfigReply LoadCaptureConfig()
{
    var reply = new CaptureConfigReply();
    try
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Gannet", "settings.json");
        if (!File.Exists(path)) return reply;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var doc = JsonDocument.Parse(stream);
        // Media panel policy sits at the settings root, next to CaptureRules.
        // Missing or malformed values keep the defaults instead of zeroing the
        // panel rule; the browser may be the first surface to see a new key.
        if (TryProperty(doc.RootElement, "MediaPanelMinSizeMb", out var minSize)
            && minSize.ValueKind == JsonValueKind.Number
            && minSize.TryGetInt32(out var megabytes))
        {
            reply.MediaPanelMinSizeMb = Math.Clamp(megabytes, 0, 10240);
        }
        if (TryProperty(doc.RootElement, "MediaPanelAllowTs", out var allowTs)
            && allowTs.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            reply.MediaPanelAllowTs = allowTs.GetBoolean();
        }
        var forceKey = (string?)null;
        var preventKey = (string?)null;
        if (TryProperty(doc.RootElement, "ForceCaptureKey", out var force)
            && force.ValueKind == JsonValueKind.String)
            forceKey = force.GetString();
        if (TryProperty(doc.RootElement, "PreventCaptureKey", out var prevent)
            && prevent.ValueKind == JsonValueKind.String)
            preventKey = prevent.GetString();
        (reply.ForceCaptureKey, reply.PreventCaptureKey) = SpecialKeyPolicy.Resolve(
            forceKey ?? SpecialKeyPolicy.DefaultForce,
            preventKey ?? SpecialKeyPolicy.DefaultPrevent);

        if (!TryProperty(doc.RootElement, "CaptureRules", out var rules)
            || rules.ValueKind != JsonValueKind.Object) return reply;

        if (TryProperty(rules, "FileTypes", out var fileTypes)
            && fileTypes.ValueKind == JsonValueKind.Array)
        {
            reply.FileTypes = ReadStringList(fileTypes, 512, 16);
        }
        if (TryProperty(rules, "ExcludedSites", out var sites)
            && sites.ValueKind == JsonValueKind.Array)
        {
            reply.ExcludedSites = ReadStringList(sites, 512, 512);
        }
        if (TryProperty(rules, "ExcludedAddresses", out var addresses)
            && addresses.ValueKind == JsonValueKind.Array)
        {
            reply.ExcludedAddresses = ReadStringList(addresses, 512, 2048);
        }
    }
    catch
    {
        // Locked/corrupt settings must not break capture; the connector keeps
        // its last persisted or built-in policy.
    }
    return reply;
}

static List<string> ReadStringList(JsonElement array, int maxItems, int maxLength)
{
    var result = new List<string>();
    foreach (var element in array.EnumerateArray())
    {
        if (result.Count >= maxItems) break;
        if (element.ValueKind != JsonValueKind.String) continue;
        var value = element.GetString()?.Trim() ?? "";
        if (value.Length == 0 || value.Length > maxLength) continue;
        if (value.Any(char.IsControl)) continue;
        result.Add(value);
    }
    return result;
}

static bool TryProperty(JsonElement obj, string name, out JsonElement value)
{
    if (obj.ValueKind == JsonValueKind.Object)
    {
        foreach (var property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
    }
    value = default;
    return false;
}

// Measures one already-selected DASH/HLS variant for the browser panel. The
// budget is deliberately short (12 s per track): a hover menu must not turn into
// a minute-long download. The queue uses the same Core probe with its longer
// default budget, so a panel failure only costs the label, never correctness.
static async Task<MeasureReply> MeasureStreamAsync(NmCapture? message)
{
    if (message?.Url is not { Length: > 0 } rawUrl
        || !Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri)
        || uri.Scheme is not ("http" or "https"))
    {
        return new MeasureReply { Error = "invalid url" };
    }
    var stream = message.Stream?.Trim().ToLowerInvariant() ?? "";
    if (stream is not ("dash" or "hls"))
    {
        return new MeasureReply { Error = "unsupported stream" };
    }

    var handler = HttpProtocol.Configure(new SocketsHttpHandler
    {
        UseCookies = false, // the browser hands us the exact cookie jar to replay
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(8),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2)
    });
    using var http = HttpProtocol.Configure(new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan });

    var userAgent = SanitizeUserAgent(message.UserAgent);
    if (userAgent.Length > 0)
    {
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
    }
    var referrer = message.Referrer?.Trim() ?? "";
    if (referrer.Length > 0
        && Uri.TryCreate(referrer, UriKind.Absolute, out var referrerUri)
        && referrerUri.Scheme is "http" or "https")
    {
        http.DefaultRequestHeaders.TryAddWithoutValidation("Referer", referrer);
    }
    var cookieHeader = BuildCookieHeader(SanitizeCookies(message.Cookies));
    if (cookieHeader.Length > 0)
    {
        http.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", cookieHeader);
    }
    // Match the browser's media fetches: some CDNs vary auth by Accept/Origin.
    http.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "*/*");
    http.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");

    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(42));
    var budget = TimeSpan.FromSeconds(12);
    try
    {
        if (stream == "dash")
        {
            var plan = await DashDownloader.PrepareAsync(http, uri,
                message.DashVideoId?.Trim(), message.DashAudioId?.Trim(), cts.Token, budget);
            return new MeasureReply
            {
                Ok = plan.TotalBytes > 0,
                TotalBytes = plan.TotalBytes,
                Quality = plan.Quality,
                DurationSec = Math.Round(plan.Duration.TotalSeconds, 1),
                Container = "mp4",
                Error = plan.TotalBytes > 0 ? null : "no bytes measured"
            };
        }

        var hls = await HlsDownloader.PrepareAsync(http, uri,
            message.DashAudioId?.Trim(), cts.Token, budget);
        return new MeasureReply
        {
            Ok = hls.TotalBytes > 0,
            TotalBytes = hls.TotalBytes,
            Quality = hls.Variant,
            DurationSec = Math.Round(hls.Media.DurationSeconds, 1),
            Container = hls.Media.IsFmp4 ? "mp4" : "ts",
            Error = hls.TotalBytes > 0 ? null : "no bytes measured"
        };
    }
    catch (OperationCanceledException)
    {
        return new MeasureReply { Error = "timeout" };
    }
    catch
    {
        // Never surface exception text: manifest URLs can carry playback tokens.
        return new MeasureReply { Error = "measure failed" };
    }
}

static string BuildCookieHeader(IReadOnlyList<NmCookie> cookies)
{
    var parts = new List<string>(cookies.Count);
    foreach (var cookie in cookies)
    {
        var name = cookie.Name ?? "";
        if (name.Length == 0) continue;
        // A cookie name is a token; refusing delimiters keeps a hostile page from
        // injecting extra header lines through the browser's cookie jar.
        if (name.Any(ch => ch is ';' or ',' or '=' or ' ' or '\t' or '\r' or '\n')) continue;
        parts.Add(name + "=" + (cookie.Value ?? ""));
        if (parts.Count >= 64) break;
    }
    return string.Join("; ", parts);
}

static async Task<byte[]?> ReadMessageAsync(Stream stream)
{
    var lenBuf = new byte[4];
    var read = 0;
    while (read < 4)
    {
        var n = await stream.ReadAsync(lenBuf.AsMemory(read, 4 - read));
        if (n == 0)
        {
            if (read == 0) return null;
            throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "Truncated native frame header.");
        }
        read += n;
    }
    var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32LittleEndian(lenBuf);
    const int MaxNativeFrameBytes = 2 * 1024 * 1024;
    if (length <= 0 || length > MaxNativeFrameBytes)
    {
        throw new CaptureProtocolException("ERR_FRAME_TOO_LARGE", $"Native frame size {length} out of bounds.");
    }
    var payload = new byte[length];
    var offset = 0;
    while (offset < length)
    {
        var n = await stream.ReadAsync(payload.AsMemory(offset, length - offset));
        if (n == 0) throw new CaptureProtocolException("ERR_INVALID_ENVELOPE", "Truncated native frame payload.");
        offset += n;
    }
    return payload;
}

static async Task WriteMessageAsync(Stream stream, string json)
{
    var payload = Encoding.UTF8.GetBytes(json);
    if (payload.Length > CaptureIpcProtocol.MaxFrameBytes)
    {
        payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
            new HostReply { Ok = false, Error = "ERR_FRAME_TOO_LARGE" }, NmJson.CamelCase));
    }
    await CaptureIpcProtocol.WriteFrameAsync(stream, payload);
    await stream.FlushAsync();
}

static async Task<bool> ForwardToShellAsync(IReadOnlyList<CaptureItemMessage> items, bool isBatch, bool autoStart, string sourceBrowser)
{
    // Single legacy captures must stay single: the shell opens the File Info
    // dialog for them. Only a media-panel list becomes a batch, and only an
    // explicit panel confirmation carries autoStart=true.
    CaptureEnvelope envelope;
    if (isBatch)
    {
        var batch = items.Select(item => new CaptureBatch
        {
            Url = item.Url,
            Referrer = item.Referrer,
            Name = item.Name,
            Kind = item.Kind,
            Stream = item.Stream,
            DashVideoId = item.DashVideoId,
            DashAudioId = item.DashAudioId,
            DashTextId = item.DashTextId,
            UserAgent = item.UserAgent,
            Source = item.Source,
            BrowserStartedAt = item.BrowserStartedAt,
            BrowserDownloadId = item.BrowserDownloadId,
            Cookies = item.Cookies,
            AutoStart = autoStart
        }).ToList();
        envelope = CaptureIpcProtocol.CreateEnvelope("BatchCaptureRequest", sourceBrowser, batch);
    }
    else
    {
        var item = items[0];
        var payload = new CaptureBatch
        {
            Url = item.Url,
            Referrer = item.Referrer,
            Name = item.Name,
            Kind = item.Kind,
            Stream = item.Stream,
            DashVideoId = item.DashVideoId,
            DashAudioId = item.DashAudioId,
            DashTextId = item.DashTextId,
            UserAgent = item.UserAgent,
            Source = item.Source,
            BrowserStartedAt = item.BrowserStartedAt,
            BrowserDownloadId = item.BrowserDownloadId,
            FileSize = item.FileSize,
            Mime = item.Mime,
            Cookies = item.Cookies
        };
        var type = !string.IsNullOrWhiteSpace(payload.Stream) ? "CaptureMediaStreamRequest" : "CaptureDownloadRequest";
        envelope = CaptureIpcProtocol.CreateEnvelope(type, sourceBrowser, payload);
    }
    return await SendToShellPipeAsync(envelope);
}

static async Task<HostReply> OpenBrowserStreamAsync(NmCapture? message, string sourceBrowser)
{
    if (message is null)
    {
        return new HostReply { Ok = false, Error = "invalid stream request" };
    }

    // Ensure Gannet.Shell is running (auto-launches it if closed)
    var pingEnvelope = CaptureIpcProtocol.CreateEnvelope("Ping", sourceBrowser, new { });
    if (!await SendToShellPipeAsync(pingEnvelope))
    {
        return new HostReply { Ok = false, Error = "Gannet is not running (or its capture pipe is busy)" };
    }

    var bridgePath = ProfileRoot.UnderRoot("stream-bridge.json");
    int port = 0;
    string? token = null;
    for (int i = 0; i < 20; i++)
    {
        try
        {
            if (File.Exists(bridgePath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(bridgePath));
                if (doc.RootElement.TryGetProperty("port", out var pEl) && pEl.TryGetInt32(out port) && port > 0
                    && doc.RootElement.TryGetProperty("token", out var tEl) && tEl.ValueKind == JsonValueKind.String)
                {
                    token = tEl.GetString();
                    if (!string.IsNullOrWhiteSpace(token)) break;
                }
            }
        }
        catch { }
        await Task.Delay(100);
    }

    if (port <= 0 || string.IsNullOrWhiteSpace(token))
    {
        return new HostReply { Ok = false, Error = "Gannet stream bridge is unavailable" };
    }

    try
    {
        using var handler = new SocketsHttpHandler { UseProxy = false, ConnectTimeout = TimeSpan.FromSeconds(5) };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(5) };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/api/open");
        req.Headers.TryAddWithoutValidation("X-Gannet-Bridge-Token", token);
        var openBody = JsonSerializer.Serialize(new
        {
            url = message.Url ?? "",
            name = message.Name ?? "",
            fileSize = message.FileSize ?? -1,
            mime = message.Mime ?? "",
            referrer = message.Referrer ?? "",
            source = NormalizeSource(message.Source),
            userAgent = SanitizeUserAgent(message.UserAgent)
        }, NmJson.CamelCase);
        req.Content = new StringContent(openBody, Encoding.UTF8, "application/json");
        using var resp = await http.SendAsync(req);
        var respJson = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
        {
            return new HostReply { Ok = false, Error = $"stream bridge HTTP {(int)resp.StatusCode}" };
        }
        var reply = JsonSerializer.Deserialize<HostReply>(respJson, NmJson.Insensitive);
        return reply ?? new HostReply { Ok = false, Error = "empty stream bridge reply" };
    }
    catch (Exception ex)
    {
        return new HostReply { Ok = false, Error = ex.Message };
    }
}

static bool IsLoopbackBridgeUrl(string? rawUrl, string requiredPrefix)
{
    if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri)) return false;
    return string.Equals(uri.Scheme, "http", StringComparison.OrdinalIgnoreCase)
        && string.Equals(uri.Host, "127.0.0.1", StringComparison.Ordinal)
        && uri.Port > 0
        && uri.AbsolutePath.StartsWith(requiredPrefix, StringComparison.Ordinal);
}

static async Task<HostReply> PushBrowserStreamChunkAsync(NmCapture? message)
{
    if (message is null || !IsLoopbackBridgeUrl(message.PushUrl, "/push/") || string.IsNullOrWhiteSpace(message.Token))
    {
        return new HostReply { Ok = false, Error = "invalid chunk target" };
    }

    byte[] bytes;
    try
    {
        bytes = string.IsNullOrEmpty(message.B64) ? Array.Empty<byte>() : Convert.FromBase64String(message.B64);
    }
    catch
    {
        return new HostReply { Ok = false, Error = "invalid chunk base64" };
    }

    try
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, message.PushUrl);
        req.Headers.TryAddWithoutValidation("X-Gannet-Stream-Token", message.Token);
        req.Content = new ByteArrayContent(bytes);
        req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        using var resp = await BridgeLoopbackClient.Http.SendAsync(req);
        return resp.IsSuccessStatusCode
            ? new HostReply { Ok = true }
            : new HostReply { Ok = false, Error = $"stream push HTTP {(int)resp.StatusCode}" };
    }
    catch (Exception ex)
    {
        return new HostReply { Ok = false, Error = ex.Message };
    }
}

static async Task<HostReply> FinishBrowserStreamAsync(NmCapture? message)
{
    if (message is null || !IsLoopbackBridgeUrl(message.FinishUrl, "/finish/") || string.IsNullOrWhiteSpace(message.Token))
    {
        return new HostReply { Ok = false, Error = "invalid finish target" };
    }

    try
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, message.FinishUrl);
        req.Headers.TryAddWithoutValidation("X-Gannet-Stream-Token", message.Token);
        var body = JsonSerializer.Serialize(new { error = string.IsNullOrEmpty(message.Error) ? null : message.Error }, NmJson.CamelCase);
        req.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var resp = await BridgeLoopbackClient.Http.SendAsync(req);
        return resp.IsSuccessStatusCode
            ? new HostReply { Ok = true }
            : new HostReply { Ok = false, Error = $"stream finish HTTP {(int)resp.StatusCode}" };
    }
    catch (Exception ex)
    {
        return new HostReply { Ok = false, Error = ex.Message };
    }
}

static async Task<HostReply> CancelBrowserStreamAsync(NmCapture? message)
{
    if (message is null || !IsLoopbackBridgeUrl(message.CancelUrl, "/cancel/") || string.IsNullOrWhiteSpace(message.Token))
    {
        return new HostReply { Ok = false, Error = "invalid cancel target" };
    }

    try
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, message.CancelUrl);
        req.Headers.TryAddWithoutValidation("X-Gannet-Stream-Token", message.Token);
        using var resp = await BridgeLoopbackClient.Http.SendAsync(req);
        return new HostReply { Ok = resp.IsSuccessStatusCode };
    }
    catch (Exception ex)
    {
        return new HostReply { Ok = false, Error = ex.Message };
    }
}

static async Task<bool> ForwardStagedToShellAsync(NmCapture? message, string sourceBrowser)
{
    if (message is null || string.IsNullOrWhiteSpace(message.StagedFilePath)) return false;
    var source = !string.IsNullOrWhiteSpace(message.Source) ? message.Source.Trim().ToLowerInvariant() : "browser";
    var defaultUrl = source switch
    {
        "whatsapp" => "https://web.whatsapp.com/",
        "telegram" => "https://web.telegram.org/",
        _ => "https://browser.download/"
    };
    var payload = new CaptureBatch
    {
        Url = !string.IsNullOrWhiteSpace(message.Url) ? message.Url : defaultUrl,
        Referrer = message.Referrer ?? defaultUrl,
        Name = !string.IsNullOrWhiteSpace(message.Name) ? message.Name : Path.GetFileName(message.StagedFilePath),
        Kind = message.Kind ?? "",
        Source = source,
        StagedFilePath = message.StagedFilePath,
        FileSize = message.FileSize,
        Mime = message.Mime,
        UserAgent = SanitizeUserAgent(message.UserAgent)
    };
    return await SendToShellPipeAsync(CaptureIpcProtocol.CreateEnvelope("CaptureDownloadRequest", sourceBrowser, payload));
}

static async Task<CaptureResponse?> TrySendShellPipeOnceForResponseAsync(
    CaptureEnvelope envelope, int connectTimeoutMs, int ioTimeoutMs = 1500)
{
    try
    {
        using var client = CaptureIpcProtocol.CreateClient(PipeDirection.InOut);
        await client.ConnectAsync(connectTimeoutMs);
        CaptureIpcProtocol.ValidateConnectedOwner(client);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(ioTimeoutMs));
        await CaptureIpcProtocol.WriteFrameAsync(client, CaptureIpcProtocol.Serialize(envelope), cts.Token);
        var responseFrame = await CaptureIpcProtocol.ReadFrameAsync(client, cts.Token);
        if (responseFrame is null) return null;
        return CaptureIpcProtocol.ParseResponse(responseFrame);
    }
    catch (CaptureProtocolException)
    {
        return null;
    }
    catch (Exception)
    {
        return null;
    }
}

static async Task<bool> TrySendShellPipeOnceAsync(CaptureEnvelope envelope, int connectTimeoutMs)
{
    var response = await TrySendShellPipeOnceForResponseAsync(envelope, connectTimeoutMs);
    return response is not null && response.InReplyTo == envelope.MessageId && response.Status == "Accepted";
}

static async Task<bool> SendToShellPipeAsync(CaptureEnvelope envelope)
{
    for (var attempt = 0; attempt < 2; attempt++)
    {
        if (await TrySendShellPipeOnceAsync(envelope, attempt == 0 ? 1000 : 5000))
        {
            return true;
        }
        if (attempt == 0)
        {
            try
            {
                var baseDir = AppContext.BaseDirectory;
                var shellPath = Path.GetFullPath(Path.Combine(baseDir, "..", "app", "Gannet.Shell.exe"));
                if (File.Exists(shellPath))
                {
                    var psi = SafeChildWorkingDirectory.Apply(new System.Diagnostics.ProcessStartInfo(shellPath)
                    {
                        UseShellExecute = true
                    });
                    System.Diagnostics.Process.Start(psi);
                    await Task.Delay(1200);
                }
            }
            catch
            {
            }
        }
    }
    return false;
}

internal static class BridgeLoopbackClient
{
    public static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(5)
    })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };
}

internal sealed class NmCapture
{
    public string? Type { get; set; }
    public string? Url { get; set; }
    public string? Referrer { get; set; }
    public string? Name { get; set; }
    public string? Kind { get; set; }
    public string? Stream { get; set; }
    public string? DashVideoId { get; set; }
    public string? DashAudioId { get; set; }
    public string? DashTextId { get; set; }
    public string? UserAgent { get; set; }
    public string? Source { get; set; }
    public string? BrowserStartedAt { get; set; }
    public long? BrowserDownloadId { get; set; }
    public bool AutoStart { get; set; }
    public string? StagedFilePath { get; set; }
    public long? FileSize { get; set; }
    public string? Mime { get; set; }
    public string? ReqId { get; set; }
    public string? PushUrl { get; set; }
    public string? FinishUrl { get; set; }
    public string? CancelUrl { get; set; }
    public string? Token { get; set; }
    public string? B64 { get; set; }
    public string? Error { get; set; }
    public string? Site { get; set; }
    public string? Rule { get; set; }
    public List<NmCookie>? Cookies { get; set; }
    public List<NmItem>? Items { get; set; }
}

internal sealed class NmItem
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
    public string? Source { get; set; }
    public bool? AutoStart { get; set; }
    public string? BrowserStartedAt { get; set; }
    public long? BrowserDownloadId { get; set; }
    public long? FileSize { get; set; }
    public string? Mime { get; set; }
    public string? ReqId { get; set; }
    public string? PushUrl { get; set; }
    public string? FinishUrl { get; set; }
    public string? CancelUrl { get; set; }
    public string? Token { get; set; }
    public string? B64 { get; set; }
    public string? Error { get; set; }
    public string? Site { get; set; }
    public string? Rule { get; set; }
    public List<NmCookie>? Cookies { get; set; }
}

internal sealed class NmCookie
{
    public string? Name { get; set; }
    public string? Value { get; set; }
    public string? Domain { get; set; }
    public string? Path { get; set; }
    public bool Secure { get; set; }
    public bool HttpOnly { get; set; }
    public double? ExpirationDate { get; set; }
}

internal sealed class CaptureItemMessage
{
    public string Url { get; set; } = "";
    public string Referrer { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Stream { get; set; } = "";
    public string DashVideoId { get; set; } = "";
    public string DashAudioId { get; set; } = "";
    public string DashTextId { get; set; } = "";
    public string UserAgent { get; set; } = "";
    public string Source { get; set; } = "";
    public string? BrowserStartedAt { get; set; }
    public long? BrowserDownloadId { get; set; }
    public long? FileSize { get; set; }
    public string? Mime { get; set; }
    public List<NmCookie> Cookies { get; set; } = [];
}

internal sealed class CaptureBatch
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
    public string? Source { get; set; }
    public string? BrowserStartedAt { get; set; }
    public long? BrowserDownloadId { get; set; }
    public string? StagedFilePath { get; set; }
    public long? FileSize { get; set; }
    public string? Mime { get; set; }
    public string? ReqId { get; set; }
    public string? PushUrl { get; set; }
    public string? FinishUrl { get; set; }
    public string? CancelUrl { get; set; }
    public string? Token { get; set; }
    public string? B64 { get; set; }
    public string? Error { get; set; }
    public string? Site { get; set; }
    public string? Rule { get; set; }
    public List<NmCookie>? Cookies { get; set; }
    public List<CaptureItemMessage>? Items { get; set; }
    public bool AutoStart { get; set; }
}

internal sealed class HostReply
{
    public string? ReqId { get; set; }
    public bool Ok { get; set; }
    public bool Connected { get; set; }
    public int Count { get; set; }
    public string? Error { get; set; }
    public string? StreamId { get; set; }
    public string? Token { get; set; }
    public string? PushUrl { get; set; }
    public string? FinishUrl { get; set; }
    public string? CancelUrl { get; set; }
    public Dictionary<string, bool>? Capabilities { get; set; }
    public long? TotalSpeedBytesPerSec { get; set; }
    public int? ActiveCount { get; set; }
    public bool? Blocked { get; set; }
    public string? Site { get; set; }
    public string? Rule { get; set; }
}

internal sealed class MeasureReply
{
    public bool Ok { get; set; }
    public long TotalBytes { get; set; }
    public string? Quality { get; set; }
    public double DurationSec { get; set; }
    public string? Container { get; set; }
    public string? Error { get; set; }
}

internal sealed class CaptureConfigReply
{
    public bool Ok { get; set; } = true;
    public int Version { get; set; } = 1;
    public List<string>? FileTypes { get; set; }
    public List<string> ExcludedSites { get; set; } = new();
    public List<string> ExcludedAddresses { get; set; } = new();
    public int MediaPanelMinSizeMb { get; set; } = 1;
    public bool MediaPanelAllowTs { get; set; } = false;
    public string ForceCaptureKey { get; set; } = SpecialKeyPolicy.DefaultForce;
    public string PreventCaptureKey { get; set; } = SpecialKeyPolicy.DefaultPrevent;
}

// Browser JSON is camelCase and ours is case-insensitive on parse; replies go
// out camelCase so extension JS reads them naturally (resp.ok / resp.error).
internal static class NmJson
{
    public static readonly JsonSerializerOptions Insensitive = new() { PropertyNameCaseInsensitive = true };
    public static readonly JsonSerializerOptions CamelCase = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}
