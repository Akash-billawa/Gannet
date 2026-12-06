using System.Net;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Builds a browser URL for a pre-filled GitHub issue. Nothing is uploaded here:
/// the helper copies the full report to the clipboard and opens this URL, and
/// the user pastes it. No token is ever embedded.
/// </summary>
public static class GitHubIssueUrl
{
    public const int DefaultMaxUrlLength = 2000;

    public static string BuildNewIssueUrl(CrashReport report, string ownerRepo,
        int maxUrlLength = DefaultMaxUrlLength)
    {
        if (!TryParseRepo(ownerRepo, out var owner, out var repo))
            throw new ArgumentException("Repository must be owner/repo.", nameof(ownerRepo));
        if (maxUrlLength < 256) maxUrlLength = 256;

        var title = BuildTitle(report);
        var encodedTitle = WebUtility.UrlEncode(title);
        var prefix = $"https://github.com/{owner}/{repo}/issues/new?title={encodedTitle}&body=";
        foreach (var frameCount in new[] { 8, 5, 3, 0 })
        {
            var body = BuildBody(report, frameCount);
            var url = prefix + WebUtility.UrlEncode(body);
            if (url.Length <= maxUrlLength) return url;
        }

        // The title itself can be pathological. Keep a useful minimum rather
        // than returning an unusable URL.
        var minimalBody = WebUtility.UrlEncode(
            $"Fingerprint: {report.Fingerprint}\n\n" +
            "Full report copied to the clipboard; paste it here.");
        var minimalTitle = WebUtility.UrlEncode("[Crash] " + report.Kind);
        var minimalPrefix = $"https://github.com/{owner}/{repo}/issues/new?title={minimalTitle}&body=";
        return minimalPrefix + minimalBody;
    }

    public static string BuildTitle(CrashReport report)
    {
        var type = report.Error?.Type;
        if (string.IsNullOrWhiteSpace(type)) type = report.Kind;
        var message = report.Error?.Message;
        if (string.IsNullOrWhiteSpace(message)) message = report.Summary;
        var title = $"[Crash] {type}: {message}";
        title = title.ReplaceLineEndings(" ");
        if (title.Length > 140) title = title[..137].TrimEnd() + "...";
        return title;
    }

    public static string BuildBody(CrashReport report, int frameCount)
    {
        var frames = report.StackTrace.Where(f => f.IsApp).Take(Math.Max(0, frameCount)).ToArray();
        if (frames.Length == 0) frames = report.StackTrace.Take(Math.Max(0, frameCount)).ToArray();

        var body = new System.Text.StringBuilder();
        body.AppendLine($"Summary: {report.Summary}");
        body.AppendLine($"Fingerprint: {report.Fingerprint}");
        body.AppendLine($"Crash type: {report.Kind}");
        body.AppendLine();
        body.AppendLine("Top frames:");
        body.AppendLine("```text");
        if (frames.Length == 0) body.AppendLine("unavailable");
        else foreach (var frame in frames) body.AppendLine(frame.Text);
        body.AppendLine("```");
        body.AppendLine();
        body.AppendLine("The full report was copied to the clipboard; paste it here.");
        body.AppendLine("The crash dump is attached manually if the user chose to include it.");
        return body.ToString();
    }

    public static string BuildSearchApiUrl(string ownerRepo, string fingerprint)
    {
        if (!TryParseRepo(ownerRepo, out var owner, out var repo))
            throw new ArgumentException("Repository must be owner/repo.", nameof(ownerRepo));
        var query = $"repo:{owner}/{repo} in:body \"{fingerprint}\"";
        return "https://api.github.com/search/issues?q=" + WebUtility.UrlEncode(query);
    }

    public static string BuildIssueWebUrl(string ownerRepo, int number)
    {
        if (!TryParseRepo(ownerRepo, out var owner, out var repo))
            throw new ArgumentException("Repository must be owner/repo.", nameof(ownerRepo));
        return $"https://github.com/{owner}/{repo}/issues/{number}";
    }

    public static bool TryParseRepo(string? ownerRepo, out string owner, out string repo)
    {
        owner = "";
        repo = "";
        if (string.IsNullOrWhiteSpace(ownerRepo) || ownerRepo.Contains("OWNER", StringComparison.OrdinalIgnoreCase))
            return false;
        var parts = ownerRepo.Trim().Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        owner = parts[0];
        repo = parts[1];
        return IsSafeSegment(owner) && IsSafeSegment(repo);
    }

    private static bool IsSafeSegment(string value) =>
        value.Length > 0 && value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.');
}
