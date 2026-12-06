namespace Gannet.Core.Updates;

public sealed record SemanticVersion(int Major, int Minor, int Patch) : IComparable<SemanticVersion>
{
    public static bool TryParse(string? text, out SemanticVersion version)
    {
        version = new SemanticVersion(0, 0, 0);
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.TrimStart('v', 'V').Split('.');
        if (parts.Length != 3) return false;
        if (!int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor)
            || !int.TryParse(parts[2], out var patch)) return false;
        if (major < 0 || minor < 0 || patch < 0) return false;
        version = new SemanticVersion(major, minor, patch);
        return true;
    }

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
    public int CompareTo(SemanticVersion? other)
    {
        if (other is null) return 1;
        var result = Major.CompareTo(other.Major);
        if (result != 0) return result;
        result = Minor.CompareTo(other.Minor);
        return result != 0 ? result : Patch.CompareTo(other.Patch);
    }
    public static bool operator <(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(SemanticVersion a, SemanticVersion b) => a.CompareTo(b) >= 0;
}

public sealed record SignedUpdateEnvelope(string KeyId, string SignatureBase64, string PayloadBase64);

public sealed record UpdateManifest(
    string Version,
    string Channel,
    DateTimeOffset PublishedUtc,
    DateTimeOffset ExpiresUtc,
    string ReleaseNotesMarkdown,
    string InstallerUrl,
    string InstallerSha256,
    long InstallerSizeBytes,
    string? ExpectedSignerThumbprint = null);

public sealed record UpdatePolicyState(
    bool AutoCheckEnabled = false,
    int CheckIntervalDays = 7,
    DateTimeOffset? LastCheckedUtc = null,
    string? SnoozedVersion = null,
    DateTimeOffset? SnoozeUntilUtc = null)
{
    public static UpdatePolicyState Default => new();
}

public enum UpdateCheckOutcome
{
    UpToDate, UpdateAvailable, Snoozed, Failed, Disabled
}

public sealed record UpdateCheckResult(
    UpdateCheckOutcome Outcome,
    UpdateManifest? Manifest,
    string? ErrorCode,
    string? UserMessage);

public sealed record StagedUpdateResult(
    bool IsSuccess,
    string? StagedPath,
    string? ErrorCode,
    string? Reason);

public enum AuthenticodeStatus { Valid, Unsigned, InvalidSignature, UntrustedSigner, UntrustedChain, Error }

public sealed record AuthenticodeVerificationResult(
    AuthenticodeStatus Status,
    string? SignerSubject,
    string? SignerThumbprint,
    string? Detail,
    int? RawHResult = null);

public enum UpdateStage
{
    Checking,
    UpToDate,
    UpdateAvailable,
    Snoozed,
    Downloading,
    Paused,
    Cancelled,
    Verifying,
    ReadyToInstall,
    Installing,
    Success,
    Failed
}

public enum PublisherSignatureStatus
{
    None,
    Valid,
    Invalid,
    Untrusted,
    Error
}

public sealed record UpdateProgress(
    UpdateStage Stage,
    long BytesDownloaded,
    long? TotalBytes,
    double SpeedBytesPerSecond,
    TimeSpan? TimeLeft,
    string? Message = null);

public sealed record UpdateVerificationResult(
    bool SizeOk,
    bool Sha256Ok,
    bool ManifestSignatureOk,
    PublisherSignatureStatus PublisherSignature,
    string? PublisherDetail = null);

public sealed record UpdateDownloadResult(
    bool IsSuccess,
    string? StagedPath,
    string? ErrorCode,
    string? Reason,
    UpdateVerificationResult? Verification,
    string? FinalUrl,
    bool Resumed,
    bool Restarted,
    long? RequiredBytes = null,
    long? AvailableBytes = null);
