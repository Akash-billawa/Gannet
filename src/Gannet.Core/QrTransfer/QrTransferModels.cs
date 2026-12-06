namespace Gannet.Core.QrTransfer;

/// <summary>
/// Exception thrown when building or validating a multi-QR transfer fails.
/// </summary>
public sealed class QrTransferException : Exception
{
    public string Code { get; }

    public QrTransferException(string code, string message) : base(message)
    {
        Code = code;
    }
}

/// <summary>
/// Protocol constants and limits for the Gannet multi-QR download transfer format.
/// </summary>
public static class QrTransferConstants
{
    public const string TypeTag = "gannet.download-transfer";
    public const int Version = 1;
    public const int MaxPayloadBytes = 65_536;
    public const int MaxPartCount = 200;
    public const int MaxEnvelopeChars = 4096;
    /// <summary>
    /// Target encoded payload bytes per QR part; smaller parts produce lower-version QR codes that phone cameras decode faster.
    /// </summary>
    public const int TargetPayloadBytesPerPart = 100;
    public const int MaxTransferItems = 200;

    public const string CipherNone = "none";
    public const string CipherAesGcm = "aes-gcm-pbkdf2-v1";

    public const string CompressionNone = "none";
    public const string CompressionGzip = "gzip";
}

/// <summary>
/// Options controlling chunking, compression, and optional passphrase encryption.
/// </summary>
public sealed record QrTransferOptions
{
    public int TargetPayloadBytesPerPart { get; init; } = QrTransferConstants.TargetPayloadBytesPerPart;
    public bool UseGzip { get; init; } = true;
    public string? Passphrase { get; init; } = null;
    public int Pbkdf2Iterations { get; init; } = 100_000;

    public static QrTransferOptions Default { get; } = new();
}

/// <summary>
/// Decoded representation of a single QR transfer envelope part.
/// </summary>
public sealed record QrTransferEnvelope
{
    public string Type { get; init; } = "";
    public int Version { get; init; }
    public string TransferId { get; init; } = "";
    public int PartIndex { get; init; }
    public int PartCount { get; init; }
    public string PayloadSha256 { get; init; } = "";
    public int PlaintextLength { get; init; }
    public string Compression { get; init; } = "";
    public string Cipher { get; init; } = "";
    public int Pbkdf2Iterations { get; init; }
    public string PayloadPart { get; init; } = "";
}

/// <summary>
/// Output of building a multi-QR transfer from a JSON payload.
/// </summary>
public sealed record QrTransferBuildResult
{
    public string TransferId { get; init; } = "";
    public string PayloadSha256 { get; init; } = "";
    public int PartCount { get; init; }
    public int PlaintextLength { get; init; }
    public bool Compressed { get; init; }
    public bool Encrypted { get; init; }
    public IReadOnlyList<string> Envelopes { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Result of strictly parsing a single QR envelope JSON string.
/// </summary>
public sealed record QrTransferParseResult
{
    public bool Success { get; init; }
    public QrTransferEnvelope? Envelope { get; init; }
    public string? ErrorCode { get; init; }
    public string? Reason { get; init; }

    public static QrTransferParseResult Ok(QrTransferEnvelope envelope) =>
        new() { Success = true, Envelope = envelope };

    public static QrTransferParseResult Fail(string code, string reason) =>
        new() { Success = false, ErrorCode = code, Reason = reason };
}

/// <summary>
/// Result of reconstructing and verifying a JSON payload from ordered QR envelopes.
/// </summary>
public sealed record QrTransferReconstructionResult
{
    public bool Success { get; init; }
    public string? PayloadJson { get; init; }
    public string? ErrorCode { get; init; }
    public string? Reason { get; init; }

    public static QrTransferReconstructionResult Ok(string payloadJson) =>
        new() { Success = true, PayloadJson = payloadJson };

    public static QrTransferReconstructionResult Fail(string code, string reason) =>
        new() { Success = false, ErrorCode = code, Reason = reason };
}
