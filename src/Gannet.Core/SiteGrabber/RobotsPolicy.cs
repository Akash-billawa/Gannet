using System.Globalization;
using Gannet.Core.Networking;
using Gannet.Core.Security;

namespace Gannet.Core.SiteGrabber;

public sealed class RobotsRuleset
{
    private readonly List<(string Agent, bool Allow, string Pattern)> _rules = new();
    private readonly List<string> _agents = new();
    private TimeSpan? _crawlDelay;

    public RobotsFetchOutcome Outcome { get; internal set; } = RobotsFetchOutcome.Disabled;
    public bool FetchedSuccessfully => Outcome == RobotsFetchOutcome.Loaded;
    public TimeSpan? CrawlDelay => _crawlDelay;
    public IReadOnlyList<string> Agents => _agents;

    internal void AddAgent(string agent) => _agents.Add(agent);
    internal void AddRule(string agent, bool allow, string pattern) => _rules.Add((agent, allow, pattern));
    internal void SetCrawlDelay(TimeSpan delay) => _crawlDelay = delay;

    public bool IsAllowed(Uri targetUri)
    {
        if (Outcome is RobotsFetchOutcome.UnavailableFailClosed) return false;
        if (Outcome is RobotsFetchOutcome.Disabled or RobotsFetchOutcome.NotFoundAllowAll) return true;

        var specific = _agents.Where(a => a.Equals("Gannet", StringComparison.OrdinalIgnoreCase)
                                          || a.StartsWith("gannet", StringComparison.OrdinalIgnoreCase)).ToArray();
        var agents = specific.Length > 0 ? specific : _agents.Where(a => a == "*").ToArray();
        var applicable = _rules.Where(r => agents.Contains(r.Agent, StringComparer.OrdinalIgnoreCase)).ToArray();
        if (applicable.Length == 0) return true;

        var path = Uri.UnescapeDataString(targetUri.PathAndQuery);
        var bestLength = -1;
        var bestAllow = true;
        foreach (var rule in applicable)
        {
            var pattern = rule.Pattern;
            var anchored = pattern.EndsWith('$');
            if (anchored) pattern = pattern[..^1];
            if (!GlobMatch(pattern, path, anchored)) continue;
            if (pattern.Length > bestLength || (pattern.Length == bestLength && rule.Allow && !bestAllow))
            {
                bestLength = pattern.Length;
                bestAllow = rule.Allow;
            }
        }
        return bestLength < 0 || bestAllow;
    }

    private static bool GlobMatch(string pattern, string value, bool anchored)
    {
        if (pattern.Length == 0) return true;
        if (anchored) return WildcardFull(pattern, value);
        // RFC 9309: without a trailing '$' a rule matches a path prefix.
        if (!pattern.Contains('*')) return value.StartsWith(pattern, StringComparison.OrdinalIgnoreCase);
        for (var length = 0; length <= value.Length; length++)
            if (WildcardFull(pattern, value[..length])) return true;
        return false;
    }

    private static bool WildcardFull(string pattern, string value)
    {
        var p = 0; var v = 0; var star = -1; var mark = 0;
        while (v < value.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?'
                || char.ToLowerInvariant(pattern[p]) == char.ToLowerInvariant(value[v])))
            { p++; v++; }
            else if (p < pattern.Length && pattern[p] == '*') { star = p++; mark = v; }
            else if (star >= 0) { p = star + 1; v = ++mark; }
            else return false;
        }
        while (p < pattern.Length && pattern[p] == '*') p++;
        return p == pattern.Length;
    }
}

public sealed class RobotsPolicy
{
    private readonly UrlGuard _guard;
    private readonly UrlValidationContext _context;
    private readonly HttpClient? _client;
    private readonly RedirectExecutor? _redirects;

    public RobotsPolicy(UrlGuard? guard = null, HttpClient? client = null, RedirectExecutor? redirects = null)
        : this(guard, client, redirects, null) { }

    internal RobotsPolicy(UrlGuard? guard, HttpClient? client, RedirectExecutor? redirects, UrlValidationContext? context)
    {
        _guard = guard ?? new UrlGuard();
        _client = client;
        _redirects = redirects;
        _context = context ?? new UrlValidationContext(UrlSourceKind.UserTypedDirect);
    }

    public async Task<RobotsRuleset> FetchAsync(Uri seedUri, int maxBytes = 524_288, CancellationToken ct = default)
    {
        var origin = new Uri(seedUri.GetLeftPart(UriPartial.Authority));
        var robotsUri = new Uri(origin, "/robots.txt");
        var validation = _guard.Validate(robotsUri.ToString(), _context);
        if (!validation.IsAllowed || validation.NormalizedUri is null)
            return new RobotsRuleset { Outcome = RobotsFetchOutcome.UnavailableFailClosed };

        var ownsClient = _client is null;
        var client = _client ?? new HttpClient(TlsPolicyFactory.CreateHardenedHandler(_guard, _context), disposeHandler: true);
        try
        {
            var redirects = _redirects ?? new RedirectExecutor(new RedirectPolicy(_guard), new EphemeralSessionHeaderStore());
            using var request = new HttpRequestMessage(HttpMethod.Get, validation.NormalizedUri);
            using var response = await redirects.SendAsync(client, request, Guid.NewGuid(), ct).ConfigureAwait(false);
            if (response.StatusCode is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone)
                return new RobotsRuleset { Outcome = RobotsFetchOutcome.NotFoundAllowAll };
            if (!response.IsSuccessStatusCode)
                return new RobotsRuleset { Outcome = RobotsFetchOutcome.UnavailableFailClosed };

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[8192];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0) break;
                if (buffer.Length + read > maxBytes)
                    return new RobotsRuleset { Outcome = RobotsFetchOutcome.UnavailableFailClosed };
                await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
            }
            var ruleset = Parse(System.Text.Encoding.UTF8.GetString(buffer.ToArray()));
            ruleset.Outcome = RobotsFetchOutcome.Loaded;
            return ruleset;
        }
        catch (Exception)
        {
            return new RobotsRuleset { Outcome = RobotsFetchOutcome.UnavailableFailClosed };
        }
        finally { if (ownsClient) client.Dispose(); }
    }

    public static RobotsRuleset Parse(string text)
    {
        var result = new RobotsRuleset();
        var currentGroup = new List<string>();
        string? delayText = null;

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Split('#', 2)[0].Trim();
            if (line.Length == 0) continue;
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;
            var key = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (key.Equals("User-agent", StringComparison.OrdinalIgnoreCase))
            {
                if (currentGroup.Count > 0) currentGroup = new List<string>();
                currentGroup.Add(value);
                result.AddAgent(value);
            }
            else if (key.Equals("Allow", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var agent in currentGroup) result.AddRule(agent, true, value);
            }
            else if (key.Equals("Disallow", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var agent in currentGroup) result.AddRule(agent, false, value);
            }
            else if (key.Equals("Crawl-delay", StringComparison.OrdinalIgnoreCase)) delayText = value;
        }

        if (double.TryParse(delayText, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds))
            result.SetCrawlDelay(TimeSpan.FromSeconds(Math.Clamp(seconds, 0,
                GrabberScopeOptions.MaxRobotsCrawlDelaySeconds)));
        result.Outcome = RobotsFetchOutcome.Loaded;
        return result;
    }
}
