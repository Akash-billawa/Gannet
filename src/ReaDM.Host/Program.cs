// ReaDM native messaging host: the browser launches this process and speaks
// the native-messaging stdio protocol - each message is 4-byte little-endian
// length + UTF-8 JSON. Every capture request {"url": ...} (legacy link capture)
// or {"items": [...]} (media panel batch) is forwarded to the running ReaDM
// shell over its ReaDM.Capture named pipe, and the result is acked back to the
// browser in the same framing. Chrome passes the extension origin as argv[1]
// (and the parent window handle as argv[2] on Windows); neither is needed.
using System.Globalization;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;

using var stdin = Console.OpenStandardInput();
using var stdout = Console.OpenStandardOutput();

while (true)
{
    var message = await ReadMessageAsync(stdin);
    if (message is null) break; // stdin closed: browser shut us down

    NmCapture? parsed = null;
    try
    {
        parsed = JsonSerializer.Deserialize<NmCapture>(message, NmJson.Insensitive);
    }
    catch (JsonException)
    {
        // fall through to the bad-request ack below
    }

    // Connector policy refresh: the extension asks the host for the current
    // Options -> File types rules. The host reads the shell's settings.json
    // directly, so a settings change applies without restarting the browser.
    if (string.Equals(parsed?.Type, "readm-config", StringComparison.OrdinalIgnoreCase))
    {
        await WriteMessageAsync(stdout, JsonSerializer.Serialize(
            LoadCaptureConfig(), NmJson.CamelCase));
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
    var forwarded = await ForwardToShellAsync(items, isBatch, parsed?.AutoStart == true);
    await WriteMessageAsync(stdout, JsonSerializer.Serialize(new HostReply
    {
        Ok = forwarded,
        Count = forwarded ? items.Count : 0,
        Error = forwarded ? null : "ReaDM is not running (or its capture pipe is busy)"
    }, NmJson.CamelCase));
}

return 0;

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
                Cookies = message.Cookies, UserAgent = message.UserAgent
            }]
            : [];
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    foreach (var item in raw.Take(64))
    {
        if (item.Url is not { Length: > 0 } candidate) continue;
        if (!Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")) continue;
        var absolute = uri.AbsoluteUri;
        var stream = item.Stream?.Trim().ToLowerInvariant() is "hls" or "dash" or "youtube" or "ytdl"
            ? item.Stream!.Trim().ToLowerInvariant()
            : "";
        var dashVideoId = stream is "dash" or "youtube" or "ytdl" ? item.DashVideoId?.Trim() ?? "" : "";
        var dashAudioId = stream is "dash" or "hls" ? item.DashAudioId?.Trim() ?? "" : "";
        if (!seen.Add($"{absolute}\n{dashVideoId}\n{dashAudioId}")) continue;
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
            Source = NormalizeSource(item.Source ?? message.Source),
            BrowserStartedAt = SanitizeStartedAt(item.BrowserStartedAt ?? message.BrowserStartedAt),
            BrowserDownloadId = item.BrowserDownloadId is > 0 ? item.BrowserDownloadId
                : message.BrowserDownloadId is > 0 ? message.BrowserDownloadId : null,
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
            "ReaDM", "settings.json");
        if (!File.Exists(path)) return reply;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var doc = JsonDocument.Parse(stream);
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

static async Task<string?> ReadMessageAsync(Stream stream)
{
    var header = new byte[4];
    if (!await ReadExactlyAsync(stream, header)) return null;
    var length = BitConverter.ToUInt32(header, 0);
    if (length == 0 || length > 1 << 20) return null; // refuse absurd sizes
    var payload = new byte[length];
    if (!await ReadExactlyAsync(stream, payload)) return null;
    return Encoding.UTF8.GetString(payload);
}

static async Task<bool> ReadExactlyAsync(Stream stream, byte[] buffer)
{
    var offset = 0;
    while (offset < buffer.Length)
    {
        var read = await stream.ReadAsync(buffer.AsMemory(offset));
        if (read <= 0) return false;
        offset += read;
    }
    return true;
}

static async Task WriteMessageAsync(Stream stream, string json)
{
    var payload = Encoding.UTF8.GetBytes(json);
    var header = BitConverter.GetBytes((uint)payload.Length); // little-endian on x86/x64
    await stream.WriteAsync(header);
    await stream.WriteAsync(payload);
    await stream.FlushAsync();
}

static async Task<bool> ForwardToShellAsync(IReadOnlyList<CaptureItemMessage> items, bool isBatch, bool autoStart)
{
    // Single legacy captures must stay single: the shell opens the File Info
    // dialog for them. Only a media-panel list becomes a batch, and only an
    // explicit panel confirmation carries autoStart=true.
    var payload = isBatch
        ? new CaptureBatch
        {
            Items = items.ToList(),
            AutoStart = autoStart,
            Source = items[0].Source
        }
        : new CaptureBatch
        {
            Url = items[0].Url,
            Referrer = items[0].Referrer,
            Name = items[0].Name,
            Kind = items[0].Kind,
            Stream = items[0].Stream,
            DashVideoId = items[0].DashVideoId,
            DashAudioId = items[0].DashAudioId,
            UserAgent = items[0].UserAgent,
            Source = items[0].Source,
            BrowserStartedAt = items[0].BrowserStartedAt,
            BrowserDownloadId = items[0].BrowserDownloadId,
            Cookies = items[0].Cookies
        };
    for (var attempt = 0; attempt < 2; attempt++)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", "ReaDM.Capture", PipeDirection.Out);
            await pipe.ConnectAsync(attempt == 0 ? 1000 : 3000);
            await using var writer = new StreamWriter(pipe) { AutoFlush = true };
            await writer.WriteLineAsync(JsonSerializer.Serialize(payload, NmJson.CamelCase));
            return true;
        }
        catch (Exception)
        {
            if (attempt == 0)
            {
                try
                {
                    var baseDir = AppContext.BaseDirectory;
                    var shellPath = Path.GetFullPath(Path.Combine(baseDir, "..", "app", "ReaDM.Shell.exe"));
                    if (File.Exists(shellPath))
                    {
                        var psi = new System.Diagnostics.ProcessStartInfo(shellPath)
                        {
                            WorkingDirectory = Path.GetDirectoryName(shellPath)!,
                            UseShellExecute = true
                        };
                        System.Diagnostics.Process.Start(psi);
                        await Task.Delay(1500);
                        continue;
                    }
                }
                catch
                {
                }
            }
        }
    }
    return false;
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
    public string? UserAgent { get; set; }
    public string? Source { get; set; }
    public string? BrowserStartedAt { get; set; }
    public long? BrowserDownloadId { get; set; }
    public bool AutoStart { get; set; }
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
    public string? UserAgent { get; set; }
    public string? Source { get; set; }
    public string? BrowserStartedAt { get; set; }
    public long? BrowserDownloadId { get; set; }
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
    public string UserAgent { get; set; } = "";
    public string Source { get; set; } = "";
    public string? BrowserStartedAt { get; set; }
    public long? BrowserDownloadId { get; set; }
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
    public string? UserAgent { get; set; }
    public string? Source { get; set; }
    public string? BrowserStartedAt { get; set; }
    public long? BrowserDownloadId { get; set; }
    public List<NmCookie>? Cookies { get; set; }
    public List<CaptureItemMessage>? Items { get; set; }
    public bool AutoStart { get; set; }
}

internal sealed class HostReply
{
    public bool Ok { get; set; }
    public int Count { get; set; }
    public string? Error { get; set; }
}

internal sealed class CaptureConfigReply
{
    public bool Ok { get; set; } = true;
    public int Version { get; set; } = 1;
    public List<string>? FileTypes { get; set; }
    public List<string> ExcludedSites { get; set; } = new();
    public List<string> ExcludedAddresses { get; set; } = new();
}

// Browser JSON is camelCase and ours is case-insensitive on parse; replies go
// out camelCase so extension JS reads them naturally (resp.ok / resp.error).
internal static class NmJson
{
    public static readonly JsonSerializerOptions Insensitive = new() { PropertyNameCaseInsensitive = true };
    public static readonly JsonSerializerOptions CamelCase = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
}
