using System.Text.Json;

namespace Gannet.Core.BrowserBridge;

public enum NativeMessageType
{
    Ping, Pong, CaptureDownload, CaptureMedia, CancelCapture, StatusQuery, Ack, Error
}

/// <summary>Which browser's native-messaging schema a host manifest targets.</summary>
public enum NativeHostTargetBrowser { Chromium, Firefox }

/// <summary>Strict native-messaging v1 envelope. The payload stays raw JSON.</summary>
public sealed record NativeMessageEnvelopeV1(
    int ProtocolVersion,
    NativeMessageType Type,
    string RequestId,
    DateTimeOffset TimestampUtc,
    JsonElement Payload = default);

public sealed record CaptureCandidate(
    string Url,
    string? FileName,
    string? ContentType,
    long KnownSizeBytes,
    string? SourceExtensionId = null);

public sealed record BrowserCaptureConfig(
    bool IsIntegrationEnabled,
    bool IsBypassKeyHeld,
    long MinCaptureSizeBytes,
    IReadOnlyList<string> ExcludedHosts,
    IReadOnlyList<string> CapturedExtensions,
    IReadOnlyList<string> CapturedMimePrefixes,
    TimeSpan HandshakeTimeout,
    int MaxQueuedMessages,
    bool AllowExplicitUnknownSize = false);

public enum CaptureDecisionReason
{
    Capture,
    IntegrationDisabled,
    BypassKeyHeld,
    SchemeOrSecurityBlocked,
    HostExcluded,
    BelowMinimumSize,
    TypeNotCaptured,
    FallbackToBrowser
}

public sealed record CaptureDecisionResult(
    CaptureDecisionReason Reason,
    string ErrorCode,
    string Detail,
    Uri? NormalizedUri = null)
{
    public bool ShouldCapture => Reason == CaptureDecisionReason.Capture;
}

/// <summary>Deliberately contains no cookie/authorization value (REQ-SEC-007).</summary>
public sealed record FilteredBrowserHeaders(
    string? Referer,
    string? UserAgent,
    string? Origin,
    bool HasSessionCookieInRam);

public enum ManifestAuditSeverity { Info, Warning, Critical }

public sealed record ManifestAuditFinding(
    string Code,
    ManifestAuditSeverity Severity,
    string Message,
    string? Key = null);

public sealed record ManifestAuditReport(IReadOnlyList<ManifestAuditFinding> Findings)
{
    public bool IsClean => !Findings.Any(f => f.Severity == ManifestAuditSeverity.Critical);
    public IReadOnlyList<ManifestAuditFinding> Critical =>
        Findings.Where(f => f.Severity == ManifestAuditSeverity.Critical).ToArray();
}

public sealed record NativeHostRegistrationSpec(
    string Name,
    string Type,
    string Path,
    IReadOnlyList<string> AllowedOrigins,
    IReadOnlyList<string> AllowedExtensions);
