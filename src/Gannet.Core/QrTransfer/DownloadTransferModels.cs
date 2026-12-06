using System.Text.Json.Serialization;

namespace Gannet.Core.QrTransfer;

/// <summary>
/// Portable cookie metadata carried with an exported or imported download item.
/// </summary>
public sealed record DownloadTransferCookie
{
    public string Name { get; init; } = "";
    public string Value { get; init; } = "";
    public string Domain { get; init; } = "";
    public string Path { get; init; } = "/";
    public bool Secure { get; init; }
    public bool HttpOnly { get; init; }
    public double? ExpirationDate { get; init; }
}

/// <summary>
/// Portable download transfer item DTO with validation state for import workflows.
/// </summary>
public sealed record DownloadTransferItem
{
    public string Kind { get; init; } = "http";
    public string Url { get; init; } = "";
    public string FileName { get; init; } = "";
    public string? SourceUrl { get; init; }
    public string? Referrer { get; init; }
    public string? UserAgent { get; init; }
    public string? AuthUser { get; init; }
    public string? AuthPass { get; init; }
    public IReadOnlyList<DownloadTransferCookie> Cookies { get; init; } = Array.Empty<DownloadTransferCookie>();
    public string? Category { get; init; }
    public int? Connections { get; init; }
    public int? SpeedLimitKbPerSec { get; init; }
    public string? ExpectedSha256 { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Omissions { get; init; } = Array.Empty<string>();
    public bool HasSensitiveData { get; init; }
    public bool IsImportable { get; init; } = true;
    public string? ErrorCode { get; init; }
    public string? Reason { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    [JsonIgnore]
    public string SafeFileName { get; init; } = "";

    [JsonIgnore]
    public string NormalizedUrl { get; init; } = "";
}

/// <summary>
/// Root portable download transfer payload carried inside multi-QR envelopes.
/// </summary>
public sealed class DownloadTransferPayload
{
    public string Kind { get; init; } = DownloadTransferMapper.PayloadKind;
    public int Version { get; init; } = DownloadTransferMapper.PayloadVersion;
    public string CreatedUtc { get; init; } = "";
    public IReadOnlyList<string> GlobalOmissions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<DownloadTransferItem> Items { get; init; } = Array.Empty<DownloadTransferItem>();
}

/// <summary>
/// Per-item validation summary produced from an imported <see cref="DownloadTransferPayload"/>.
/// </summary>
public sealed record DownloadTransferValidationResult
{
    public bool IsValid { get; init; }
    public string? ErrorCode { get; init; }
    public string? Reason { get; init; }
    public string SafeFileName { get; init; } = "";
    public string NormalizedUrl { get; init; } = "";
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}
