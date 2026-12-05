using System;
using Gannet.Core.Engine;

namespace Gannet.Core.Resolver;

// TASK 0.73 (R1): parse + infohash verification of fetched metadata bytes.
// Reuses the single canonical bencode parser (P-73-05) — no second parser.
public sealed record MetadataVerification(bool Verified, string InfoHash, string? Error, string? Detail)
{
    public static MetadataVerification Ok(string hash) => new(true, hash, null, null);
    public static MetadataVerification Fail(string? hash, string error, string? detail = null) => new(false, hash ?? string.Empty, error, detail);
}

public static class MetadataCacheVerifier
{
    public static MetadataVerification Verify(byte[]? bytes, string expectedInfoHash)
    {
        if (bytes is null || bytes.Length == 0)
            return MetadataVerification.Fail(null, "no_metadata_bytes", "empty");
        var preview = TorrentPreview.Parse(bytes);
        if (!preview.Available)
            return MetadataVerification.Fail(null, "parse_failed", preview.Error ?? "unparseable");
        var observed = TorrentInfoHash.Normalize(preview.InfoHashHex);
        if (observed is null)
            return MetadataVerification.Fail(observed, "no_infohash", "parser returned no infohash");
        if (!string.Equals(observed, expectedInfoHash, StringComparison.OrdinalIgnoreCase))
            return MetadataVerification.Fail(observed, "infohash_mismatch", $"observed={observed} expected={expectedInfoHash}");
        return MetadataVerification.Ok(observed);
    }

    public static bool IsStaleSuppressionPossible(bool filePreExisted, MetadataVerification verification)
        => filePreExisted && !verification.Verified;
}
