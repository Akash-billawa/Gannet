using Gannet.Core.Errors;
using Gannet.Core.Networking;
using Gannet.Core.Security;

namespace Gannet.Core.Schedules;

/// <summary>Conditional HEAD periodic-sync checker. Every request is SSRF-validated
/// and routed through the hardened TLS handler + manual redirect executor.</summary>
public sealed class HttpPeriodicSyncExecutor : IPeriodicSyncExecutor
{
    private readonly UrlGuard _urlGuard;
    private readonly RedirectExecutor _redirects;
    private readonly HttpClient? _injectedClient;
    private readonly UrlValidationContext _context =
        new(UrlSourceKind.UserTypedDirect);

    public HttpPeriodicSyncExecutor(UrlGuard? urlGuard = null, RedirectExecutor? redirects = null,
        HttpClient? client = null)
    {
        _urlGuard = urlGuard ?? new UrlGuard();
        _redirects = redirects ?? new RedirectExecutor(new RedirectPolicy(_urlGuard),
            new EphemeralSessionHeaderStore());
        _injectedClient = client;
    }

    public async Task<PeriodicSyncResult> CheckAsync(PeriodicSyncTarget target, ScheduleDefinition? previous,
        CancellationToken ct = default)
    {
        var validated = _urlGuard.Validate(target.Url, _context);
        if (!validated.IsAllowed || validated.NormalizedUri is null)
            return Failed(previous, validated.ErrorCode, validated.Reason);

        var ownsClient = _injectedClient is null;
        var client = _injectedClient
            ?? new HttpClient(TlsPolicyFactory.CreateHardenedHandler(_urlGuard, _context), disposeHandler: true);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, validated.NormalizedUri);
            if (previous?.LastETag is { Length: > 0 } etag)
                request.Headers.TryAddWithoutValidation("If-None-Match", etag);
            if (previous?.LastModified is { Length: > 0 } modified)
                request.Headers.TryAddWithoutValidation("If-Modified-Since", modified);

            using var response = await _redirects.SendAsync(client, request, target.ScheduleId, ct).ConfigureAwait(false);
            if ((int)response.StatusCode == 304)
                return new PeriodicSyncResult(SyncOutcome.UpToDate, previous?.LastETag,
                    previous?.LastModified, previous?.LastContentLength, null, null);

            if (!response.IsSuccessStatusCode)
                return Failed(previous,
                    ErrorCatalog.Classify(new HttpRequestException(), response.StatusCode).ToString(),
                    $"Server returned {(int)response.StatusCode}.");

            var etagNow = response.Headers.ETag?.Tag;
            var modifiedNow = response.Content.Headers.LastModified?.ToString("R");
            var lengthNow = response.Content.Headers.ContentLength;
            var firstSync = previous?.LastETag is null && previous?.LastModified is null && previous?.LastContentLength is null;
            var changed = firstSync || etagNow != previous?.LastETag
                || modifiedNow != previous?.LastModified || lengthNow != previous?.LastContentLength;

            return changed
                ? new PeriodicSyncResult(SyncOutcome.UpdateDetected, etagNow, modifiedNow, lengthNow, null, null)
                : new PeriodicSyncResult(SyncOutcome.UpToDate, etagNow, modifiedNow, lengthNow, null, null);
        }
        catch (Exception ex)
        {
            var code = ErrorCatalog.Classify(ex).ToString();
            return Failed(previous, code, ex.Message);
        }
        finally
        {
            if (ownsClient) client.Dispose();
        }
    }

    private static PeriodicSyncResult Failed(ScheduleDefinition? previous, string? code, string? reason)
        => new(SyncOutcome.Failed, previous?.LastETag, previous?.LastModified,
            previous?.LastContentLength, code, reason);
}
