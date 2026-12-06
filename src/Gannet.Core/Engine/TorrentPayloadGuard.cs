using System.Security.Cryptography;

namespace Gannet.Core.Engine;

// Decision for a pre-existing file sitting at a torrent payload target.
public enum TorrentTargetDecision
{
    // Leave the path alone and let aria2 arbitration happen (.aria2 resume
    // state, or a length-matching file with no local piece data).
    KeepForAria2,
    // The file's length matches the descriptor's declared payload length and
    // we hold the piece hashes: verify it byte-for-byte before trusting it.
    VerifyCompleteCandidate,
    // The file is foreign data (wrong length) or verifiably not the payload;
    // it must never be written over. Step aside to a free sibling instead.
    StepAside
}

// Deterministic guard for the destination of a torrent payload download.
// Everything here is pure or local-file hashing; no network, no aria2.
public static class TorrentPayloadGuard
{
    public static TorrentTargetDecision DecideTarget(
        bool targetExists,
        bool controlExists,
        long? actualSize,
        long expectedSize,
        bool piecesVerifiable)
    {
        if (!targetExists) return TorrentTargetDecision.KeepForAria2;
        // A .aria2 control file marks an in-progress or interrupted payload
        // owned by an aria2 session. It is the résumé state, not foreign
        // data - aria2 picks it up on the next run.
        if (controlExists) return TorrentTargetDecision.KeepForAria2;
        var size = actualSize ?? -1;
        if (expectedSize > 0 && piecesVerifiable && size == expectedSize)
            return TorrentTargetDecision.VerifyCompleteCandidate;
        if (expectedSize > 0 && size == expectedSize)
            // Length matches but no piece hashes available locally; aria2's
            // own hash check arbitrates (exit 0 / exit 32).
            return TorrentTargetDecision.KeepForAria2;
        return TorrentTargetDecision.StepAside;
    }

    // Verifies a single-file torrent payload against the descriptor's piece
    // hashes. Reads the file sequentially; returns false on any mismatch,
    // short/long read or I/O error - never throws, never truncates.
    public static bool VerifySingleFile(string path, byte[] pieces, long pieceLength, long expectedSize)
    {
        if (pieceLength <= 0) return false;
        if (expectedSize < 0) return false;
        if (pieces.Length == 0 || pieces.Length % 20 != 0) return false;
        var expectedCount = (int)((expectedSize + pieceLength - 1) / pieceLength);
        if (expectedCount <= 0 || pieces.Length != (long)expectedCount * 20) return false;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                1 << 20, FileOptions.SequentialScan);
            if (stream.Length != expectedSize) return false;

            var buffer = new byte[pieceLength];
            for (var piece = 0; piece < expectedCount; piece++)
            {
                var remaining = expectedSize - (long)piece * pieceLength;
                var take = (int)Math.Min(pieceLength, remaining);
                var readTotal = 0;
                while (readTotal < take)
                {
                    var read = stream.Read(buffer, readTotal, take - readTotal);
                    if (read <= 0) return false;
                    readTotal += read;
                }
                var actual = SHA1.HashData(buffer.AsSpan(0, take));
                if (!actual.AsSpan().SequenceEqual(pieces.AsSpan(piece * 20, 20))) return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
}
