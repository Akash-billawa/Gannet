using Gannet.Core.Security;

namespace Gannet.Core.BrowserBridge;

/// <summary>
/// Pure, deterministic capture decision tree (REQ-BRW-002). A failed or slow
/// desktop-host probe always degrades to a normal browser download so the user
/// never hangs (REQ-PERF-002 / THR-005).
/// </summary>
public sealed class BrowserCaptureDecisionEngine
{
    private readonly UrlGuard _urlGuard = new();
    private readonly TimeProvider _timeProvider;

    public BrowserCaptureDecisionEngine(TimeProvider? timeProvider = null)
        => _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<CaptureDecisionResult> EvaluateAsync(
        CaptureCandidate candidate,
        BrowserCaptureConfig config,
        Func<Task<bool>>? hostProbe = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(config);

        if (!config.IsIntegrationEnabled)
            return Reject(CaptureDecisionReason.IntegrationDisabled, "ERR_BRW_DISABLED",
                "The browser integration is off; the browser downloads this file normally.");
        if (config.IsBypassKeyHeld)
            return Reject(CaptureDecisionReason.BypassKeyHeld, "ERR_BRW_BYPASS",
                "The bypass key is held; the browser downloads this file normally.");

        var check = _urlGuard.Validate(candidate.Url, new UrlValidationContext(UrlSourceKind.BrowserCaptured));
        if (!check.IsAllowed || check.NormalizedUri is null
            || check.NormalizedUri.Scheme is not ("http" or "https"))
            return Reject(CaptureDecisionReason.SchemeOrSecurityBlocked,
                check.ErrorCode ?? "ERR_SCHEME_BLOCKED",
                check.Reason ?? "Only http and https capture URLs are allowed.");

        var host = check.NormalizedUri.Host.ToLowerInvariant();
        if (IsExcluded(host, config.ExcludedHosts))
            return Reject(CaptureDecisionReason.HostExcluded, "ERR_HOST_EXCLUDED",
                "This website is on your exclusion list.");

        if (candidate.KnownSizeBytes < 0)
        {
            if (!config.AllowExplicitUnknownSize)
                return Reject(CaptureDecisionReason.BelowMinimumSize, "ERR_SIZE_UNKNOWN",
                    "The file size is unknown and this source does not allow size-unknown captures.");
        }
        else if (candidate.KnownSizeBytes < config.MinCaptureSizeBytes)
            return Reject(CaptureDecisionReason.BelowMinimumSize, "ERR_SIZE_BELOW_MIN",
                "The file is below the minimum capture size.");

        if (!MatchesType(candidate, config))
            return Reject(CaptureDecisionReason.TypeNotCaptured, "ERR_TYPE_NOT_CAPTURED",
                "This file type is not configured for capture.");

        var probe = hostProbe?.Invoke() ?? Task.FromResult(true);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var timeout = Task.Delay(config.HandshakeTimeout, _timeProvider, linked.Token);
        var first = await Task.WhenAny(probe, timeout).ConfigureAwait(false);
        if (first == timeout)
            return Reject(CaptureDecisionReason.FallbackToBrowser, "ERR_NATIVE_HOST_FAILURE",
                "The desktop helper did not respond in time; continuing in the browser.");
        linked.Cancel();

        bool reachable;
        try { reachable = await probe.ConfigureAwait(false); }
        catch (Exception) { reachable = false; }
        if (!reachable)
            return Reject(CaptureDecisionReason.FallbackToBrowser, "ERR_BROWSER_DISCONNECTED",
                "The desktop helper is unavailable; continuing in the browser.");

        return new CaptureDecisionResult(CaptureDecisionReason.Capture, string.Empty,
            "The download is handed to the desktop helper.", check.NormalizedUri);
    }

    private static CaptureDecisionResult Reject(CaptureDecisionReason reason, string code, string detail)
        => new(reason, code, detail);

    private static bool IsExcluded(string host, IReadOnlyList<string> rules)
    {
        foreach (var rule in rules)
        {
            if (string.IsNullOrWhiteSpace(rule)) continue;
            var normalized = rule.Trim().ToLowerInvariant();
            if (normalized.StartsWith("*.", StringComparison.Ordinal))
            {
                var suffix = normalized[2..];
                if (suffix.Length > 0 && host.EndsWith("." + suffix, StringComparison.Ordinal)) return true;
            }
            else if (string.Equals(host, normalized, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    private static bool MatchesType(CaptureCandidate candidate, BrowserCaptureConfig config)
    {
        if (!string.IsNullOrWhiteSpace(candidate.FileName))
        {
            var extension = System.IO.Path.GetExtension(candidate.FileName).TrimStart('.').ToLowerInvariant();
            if (extension.Length > 0 && config.CapturedExtensions.Any(e =>
                    string.Equals(e.TrimStart('.').ToLowerInvariant(), extension, StringComparison.Ordinal)))
                return true;
        }
        if (!string.IsNullOrWhiteSpace(candidate.ContentType))
        {
            var contentType = candidate.ContentType.ToLowerInvariant();
            if (config.CapturedMimePrefixes.Any(p => contentType.StartsWith(p.ToLowerInvariant(), StringComparison.Ordinal)))
                return true;
        }
        return false;
    }
}
