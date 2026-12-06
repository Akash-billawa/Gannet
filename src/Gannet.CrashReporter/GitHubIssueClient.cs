using System.Net;
using System.Net.Http;
using System.Text.Json;
using Gannet.Core.Diagnostics.CrashReporting;

namespace Gannet.CrashReporter;

public sealed record GitHubIssue(int Number, string Title, string WebUrl);

/// <summary>
/// Unauthenticated, best-effort duplicate lookup. A private repository, an
/// offline machine or GitHub's anonymous rate limit all look the same here:
/// no result, no error shown. Nothing is uploaded.
/// </summary>
public static class GitHubIssueClient
{
    private static readonly HttpClient Http = CreateClient();

    public static async Task<GitHubIssue?> FindDuplicateAsync(string ownerRepo, string fingerprint,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(fingerprint) || fingerprint == "unavailable") return null;
        try
        {
            var url = GitHubIssueUrl.BuildSearchApiUrl(ownerRepo, fingerprint);
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            if (!json.RootElement.TryGetProperty("items", out var items) ||
                items.ValueKind != JsonValueKind.Array ||
                items.GetArrayLength() == 0) return null;

            var first = items[0];
            var number = first.TryGetProperty("number", out var n) ? n.GetInt32() : 0;
            var title = first.TryGetProperty("title", out var t) ? (t.GetString() ?? "") : "";
            var web = first.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "";
            if (number <= 0 || string.IsNullOrWhiteSpace(web)) return null;
            return new GitHubIssue(number, title, web);
        }
        catch
        {
            return null;
        }
    }

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("GannetCrashReporter/1.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }
}
