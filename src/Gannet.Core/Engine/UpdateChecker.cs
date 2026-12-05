using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Gannet.Core.Engine;

// How a single update check terminated. NotConfigured is a first-class outcome,
// never an error: an empty feed URL means the check was never attempted.
public enum UpdateCheckKind
{
    NotConfigured = 0,
    UpToDate = 1,
    Available = 2,
    Error = 3
}

// Result of one update check against a static HTTPS feed (GitHub releases/latest
// shape preferred; generic version/notes/url fallback accepted). Nothing here
// is persisted, telemetry-free, and the HTTP call count is zero unless a
// non-empty, http(s) feed URL is supplied.
public sealed class UpdateCheckResult
{
    public required UpdateCheckKind Kind { get; init; }

    // Semver-normalized "major.minor.patch" of the release, when one was found.
    public string? Version { get; init; }

    // Release notes body (verbatim, trimmed trailing whitespace). Never echoed
    // to logs or persisted.
    public string? Notes { get; init; }

    // Release page URL when the feed provides one.
    public string? Url { get; init; }

    // Human-readable reason when Kind is Error. Never includes feed bytes.
    public string? Error { get; init; }
}

// Single plain-HTTPS GET of one static feed file. By design there is no
// User-Agent customization beyond what the platform sends, no cookies, no
// retries, and no secondary requests; the checker only reports what the feed
// says. The feed URL is caller-configured (empty = never configured), so a
// clean, unconfigured build performs exactly zero network activity.
public static class UpdateChecker
{
    public const long MaxFeedBytes = 1 << 20; // 1 MiB

    public static async Task<UpdateCheckResult> CheckAsync(string? feedUrl,
        string currentVersion, CancellationToken ct = default)
        => await CheckAsync(feedUrl, currentVersion, client: null, ct).ConfigureAwait(false);

    // The caller may inject a client (used by tests); production callers pass
    // none and a dedicated per-check client is created, deliberately NOT the
    // download client, so no saved login or proxy credential can ever ride on
    // an update request.
    public static async Task<UpdateCheckResult> CheckAsync(string? feedUrl,
        string currentVersion, HttpClient? client, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(feedUrl))
            return new UpdateCheckResult { Kind = UpdateCheckKind.NotConfigured };

        if (!Uri.TryCreate(feedUrl.Trim(), UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new UpdateCheckResult
            {
                Kind = UpdateCheckKind.Error,
                Error = "update feed must be an http or https URL"
            };
        }

        // A dedicated per-call client: neither the download client nor any
        // cached credential-bearing client is ever reused for an update check.
        var ownsClient = client is null;
        var http = client ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        try
        {
            using var response = await http.GetAsync(uri,
                HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return ErrorResult($"update feed returned HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
            }
            if (response.Content.Headers.ContentLength is { } advertised && advertised > MaxFeedBytes)
            {
                return ErrorResult($"update feed is larger than the {MaxFeedBytes / 1024} KiB limit");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, ct);
                if (read == 0) break;
                buffer.Write(chunk, 0, read);
                if (buffer.Length > MaxFeedBytes)
                    return ErrorResult($"update feed is larger than the {MaxFeedBytes / 1024} KiB limit");
            }
            return ParseFeed(buffer.GetBuffer(), (int)buffer.Length, currentVersion);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return ErrorResult($"couldn't check for updates: {ex.Message}");
        }
        finally
        {
            if (ownsClient) http.Dispose();
        }
    }

    // Advance-only parse of the (small) feed JSON. Kept internal for tests;
    // internal static so the checker can be exercised without a network.
    internal static UpdateCheckResult ParseFeed(byte[] data, int length, string currentVersion)
    {
        try
        {
            using var doc = JsonDocument.Parse(data.AsMemory(0, length));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return ErrorResult("update feed response is not a JSON object");

            var tag = FeedString(root, "tag_name") ?? FeedString(root, "version")
                      ?? FeedString(root, "tag");
            if (tag is null)
                return ErrorResult("update feed response is missing a version tag");

            var feedVersion = NormalizeVersion(tag);
            if (feedVersion is null)
                return ErrorResult($"update feed version tag \"{tag}\" is not a recognizable version");

            var current = NormalizeVersion(currentVersion) ?? new Version(0, 0, 0);
            var url = FeedString(root, "html_url") ?? FeedString(root, "url");
            var notes = FeedString(root, "body") ?? FeedString(root, "notes");
            notes = notes?.TrimEnd('\r', '\n', '\t', ' ');
            if (feedVersion > current)
            {
                return new UpdateCheckResult
                {
                    Kind = UpdateCheckKind.Available,
                    Version = feedVersion.ToString(3),
                    Notes = notes,
                    Url = url
                };
            }
            return new UpdateCheckResult
            {
                Kind = UpdateCheckKind.UpToDate,
                Version = feedVersion.ToString(3)
            };
        }
        catch (JsonException ex)
        {
            return ErrorResult($"update feed returned invalid JSON: {ex.Message}");
        }
    }

    // Accepts "1.2.3", "v1.2.3", "1.2", "1.2.3+build5", "1.2.3-beta.4".
    // Prerelease tags are treated as released for comparison; trailing
    // components past two are accepted and missing components are zeros.
    private static Version? NormalizeVersion(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var text = tag.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        var suffixAt = text.IndexOfAny(new[] { '-', '+' });
        if (suffixAt >= 0) text = text[..suffixAt];
        var parts = text.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 4) return null;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major))
            return null;
        int[] rest = { 0, 0, 0 };
        for (var i = 0; i < Math.Min(rest.Length, parts.Length - 1); i++)
        {
            if (!int.TryParse(parts[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                return null;
            rest[i] = n;
        }
        return new Version(major, rest[0], rest[1], rest[2]);
    }

    internal static string? FeedString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value)) return null;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null
        };
    }

    private static UpdateCheckResult ErrorResult(string error) =>
        new() { Kind = UpdateCheckKind.Error, Error = error };
}
