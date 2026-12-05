using System.Net;
using System.Net.Http.Headers;
using Gannet.Core.Engine;
using Gannet.Core.Security;

namespace Gannet.Core.Networking;

/// <summary>
/// WP-2.2 manual HTTP request/redirect loop (REQ-ENG-010). Re-applies
/// origin-bound session headers on every hop so cross-origin redirects never
/// leak Authorization or Cookie (THR-003).
/// </summary>
public sealed class RedirectExecutor
{
    private readonly RedirectPolicy _policy;
    private readonly IEphemeralSessionHeaderStore _sessionHeaders;
    private readonly ILogRedactor _redactor;

    public RedirectExecutor(RedirectPolicy policy, IEphemeralSessionHeaderStore sessionHeaders, ILogRedactor? redactor = null)
    {
        _policy = policy;
        _sessionHeaders = sessionHeaders;
        _redactor = redactor ?? new LogRedactor();
    }

    public async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage initial,
        Guid downloadId, CancellationToken ct = default)
    {
        var current = initial;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        for (var hop = 0; hop <= ResourceLimitsPolicy.Default.MaxRedirectHops; hop++)
        {
            ApplySessionHeaders(current, downloadId);
            var response = await client.SendAsync(current, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status is not (301 or 302 or 303 or 307 or 308) || response.Headers.Location is null)
                return response;

            var decision = _policy.Evaluate(current.RequestUri!, response.Headers.Location, hop + 1, visited);
            if (!decision.IsAllowed || decision.NextUri is null)
            {
                response.Dispose();
                throw new InvalidOperationException(decision.ErrorCode ?? "ERR_REDIRECT_BLOCKED");
            }
            var next = new HttpRequestMessage(current.Method, decision.NextUri) { Version = current.Version };
            if (status is not 303)
            {
                foreach (var header in current.Headers)
                {
                    // Cross-origin credentials must NEVER be copied from the previous
                    // request; they are re-applied only via the origin-bound session store.
                    if (header.Key is "Authorization" or "Cookie" or "Proxy-Authorization") continue;
                    next.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
                if (current.Content is not null && status is 307 or 308) next.Content = current.Content;
            }
            current.Dispose();
            response.Dispose();
            current = next;
        }
        current.Dispose();
        throw new InvalidOperationException("ERR_TOO_MANY_REDIRECTS");
    }

    private void ApplySessionHeaders(HttpRequestMessage request, Guid downloadId)
    {
        if (request.RequestUri is null) return;
        _sessionHeaders.TryUseOriginHeaders(downloadId, request.RequestUri, (cookie, auth) =>
        {
            if (cookie.Length > 0) request.Headers.TryAddWithoutValidation("Cookie", System.Text.Encoding.UTF8.GetString(cookie));
            if (auth.Length > 0) request.Headers.TryAddWithoutValidation("Authorization", System.Text.Encoding.UTF8.GetString(auth));
        });
    }
}
