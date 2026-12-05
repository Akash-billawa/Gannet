using System.Security.Cryptography;

namespace Gannet.Core.Engine;

// D-031: piece-hash verification of a torrent payload against its
// descriptor's info dictionary. VerifyPayloadSelection (size-only) is not
// evidence of content integrity; this is. Used by recovery when .aria2 is
// absent and a persisted completion fact exists: a persisted fact without
// piece evidence must never promote a row to Completed.
public enum TorrentPieceEvidence
{
    // Payload bytes hash to the descriptor's SHA-1 piece digests, in info
    // dictionary order.
    Verified = 0,

    // Piece verification cannot be performed here (descriptor unavailable or
    // unparseable, missing piece data, partial file selection, or an I/O
    // failure). This is NOT evidence against the payload and NOT evidence
    // for it either.
    NotVerifiable = 1,

    // Pieces were hashed and at least one digest did not match the
    // descriptor. The bytes on disk are provably not the stamped payload.
    Mismatch = 2,
}

public static class TorrentPayloadPieces
{
    // Verifies the FULL swarm content (every file in the descriptor, in
    // Index order) against the descriptor's piece hashes. When the row
    // selected only a subset of the swarm, the unselected pieces' data is
    // absent by definition, so verification is NotVerifiable rather than a
    // guess.
    //
    // Layout matches aria2's default output behavior: a single-file torrent
    // writes <targetPath> directly; a multi-file torrent writes
    // <targetPath>/<relative path>.
    public static TorrentPieceEvidence VerifySelected(string targetPath,
        IReadOnlyList<TorrentFileInfo>? allFiles,
        IReadOnlyList<TorrentFileInfo>? selectedFiles,
        byte[]? pieces, long pieceLength)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return TorrentPieceEvidence.NotVerifiable;
        if (allFiles is null || allFiles.Count == 0) return TorrentPieceEvidence.NotVerifiable;

        var all = allFiles.OrderBy(f => f.Index).ToList();
        var selected = (selectedFiles ?? all).OrderBy(f => f.Index).ToList();

        // Swarm hashes cover the full info dictionary. A selected subset
        // cannot be hash-verified locally - never "verify" it by accident.
        if (selected.Count != all.Count) return TorrentPieceEvidence.NotVerifiable;

        long totalLength = 0;
        foreach (var file in all)
        {
            var len = Math.Max(file.Length, 0);
            totalLength = checked(totalLength + len);
        }

        // Zero-byte payloads legally carry no pieces grid at all: the
        // pieces key is absent or empty, so a digest comparison is
        // impossible and must not disqualify the row from adoption. The
        // hash proof is vacuous there, so verification reduces to: every
        // declared member exists at its declared (zero) length. A
        // non-empty member with no digests stays NotVerifiable.
        if (totalLength == 0)
        {
            var rootZero = Path.GetFullPath(targetPath);
            var rootPrefixZero = rootZero.EndsWith(Path.DirectorySeparatorChar)
                ? rootZero
                : rootZero + Path.DirectorySeparatorChar;
            var singleZero = all.Count == 1;
            try
            {
                foreach (var file in all)
                {
                    string full;
                    if (singleZero)
                    {
                        full = rootZero;
                    }
                    else
                    {
                        var relative = (file.Path ?? string.Empty).Replace('/', Path.DirectorySeparatorChar);
                        full = Path.GetFullPath(Path.Combine(rootZero, relative));
                        if (!full.StartsWith(rootPrefixZero, StringComparison.OrdinalIgnoreCase))
                            return TorrentPieceEvidence.NotVerifiable;
                    }
                    if (!File.Exists(full)) return TorrentPieceEvidence.NotVerifiable;
                    if (new FileInfo(full).Length != 0) return TorrentPieceEvidence.NotVerifiable;
                }
            }
            catch
            {
                return TorrentPieceEvidence.NotVerifiable;
            }
            return TorrentPieceEvidence.Verified;
        }

        if (pieces is null || pieces.Length == 0 || pieces.Length % 20 != 0)
            return TorrentPieceEvidence.NotVerifiable;
        if (pieceLength <= 0) return TorrentPieceEvidence.NotVerifiable;

        var expectedPieces = (totalLength + pieceLength - 1) / pieceLength;
        if (expectedPieces <= 0 || pieces.Length != expectedPieces * 20)
            return TorrentPieceEvidence.NotVerifiable;

        var rootFull = Path.GetFullPath(targetPath);
        var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;
        var singleFile = all.Count == 1;

        try
        {
            var buffer = new byte[pieceLength];
            var filled = 0;
            var pieceIndex = 0;
            long consumed = 0;

            foreach (var file in all)
            {
                string full;
                if (singleFile)
                {
                    // The payload file IS targetPath.
                    full = rootFull;
                }
                else
                {
                    var relative = (file.Path ?? string.Empty).Replace('/', Path.DirectorySeparatorChar);
                    full = Path.GetFullPath(Path.Combine(rootFull, relative));
                    if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                        return TorrentPieceEvidence.NotVerifiable;
                }
                if (!File.Exists(full)) return TorrentPieceEvidence.NotVerifiable;
                var expectedLength = Math.Max(file.Length, 0);
                var fi = new FileInfo(full);
                if (fi.Length != expectedLength) return TorrentPieceEvidence.NotVerifiable;

                using var stream = new FileStream(full, FileMode.Open, FileAccess.Read,
                    FileShare.Read, 1 << 20, FileOptions.SequentialScan);
                long remaining = expectedLength;
                while (remaining > 0)
                {
                    var take = (int)Math.Min(remaining, pieceLength - filled);
                    var read = stream.Read(buffer, filled, take);
                    if (read <= 0) return TorrentPieceEvidence.NotVerifiable;
                    filled += read;
                    remaining -= read;
                    consumed += read;
                    if (filled == (int)pieceLength || consumed == totalLength)
                    {
                        var actual = SHA1.HashData(buffer.AsSpan(0, filled));
                        if (!actual.AsSpan().SequenceEqual(pieces.AsSpan(pieceIndex * 20, 20)))
                            return TorrentPieceEvidence.Mismatch;
                        pieceIndex++;
                        Array.Clear(buffer, 0, filled);
                        filled = 0;
                    }
                }
            }

            return pieceIndex == pieces.Length / 20 && filled == 0
                ? TorrentPieceEvidence.Verified
                : TorrentPieceEvidence.Mismatch;
        }
        catch
        {
            return TorrentPieceEvidence.NotVerifiable;
        }
    }
}
