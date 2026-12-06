using System.Buffers;
using System.Security.Cryptography;
using Gannet.Core.Security;

namespace Gannet.Core.Engine;

public sealed record FinalizationResult(
    bool Succeeded,
    string? FinalFilePath,
    string? ComputedHashHex,
    MotwWriteStatus MotwStatus,
    string? ErrorCode,
    string? Reason);

public enum DestinationCollisionPolicy { AutoRename, Overwrite, FailIfExists }

/// <summary>
/// WP-2.1 integrity checker and atomic finalizer (REQ-ENG-007, REQ-SEC-010).
/// MOTW is written to the .rdmpart BEFORE the final rename so the file never
/// exists under its final name without Zone.Identifier.
/// </summary>
public sealed class IntegrityVerifier
{
    private const int HashBufferBytes = 256 * 1024;
    private readonly ISafeFileGuard _guard;
    private readonly IMotwWriter _motw;

    public IntegrityVerifier(ISafeFileGuard guard, IMotwWriter motw)
    {
        _guard = guard;
        _motw = motw;
    }

    public Task<FinalizationResult> FinalizeAsync(
        string allowedRootDir,
        string partFilePath,
        string destinationFilePath,
        long totalBytes,
        IReadOnlyList<SegmentSnapshot> segments,
        IntegrityExpectation? expectation = null,
        Uri? sourceUrl = null,
        DestinationCollisionPolicy collisionPolicy = DestinationCollisionPolicy.AutoRename,
        CancellationToken ct = default)
        => FinalizeCoreAsync(allowedRootDir, allowedRootDir, partFilePath, destinationFilePath,
            totalBytes, segments, expectation, sourceUrl, collisionPolicy, ct);

    private async Task<FinalizationResult> FinalizeCoreAsync(
        string allowedSourceRootDir,
        string allowedDestinationRootDir,
        string partFilePath,
        string destinationFilePath,
        long totalBytes,
        IReadOnlyList<SegmentSnapshot> segments,
        IntegrityExpectation? expectation = null,
        Uri? sourceUrl = null,
        DestinationCollisionPolicy collisionPolicy = DestinationCollisionPolicy.AutoRename,
        CancellationToken ct = default)
    {
        var part = _guard.ValidatePathWithinRoot(allowedSourceRootDir, partFilePath);
        var destination = _guard.ValidatePathWithinRoot(allowedDestinationRootDir, destinationFilePath);

        if (!HasFullCoverage(totalBytes, segments) || !File.Exists(part) || new FileInfo(part).Length != totalBytes)
            return Fail("ERR_CORRUPT_SEGMENTS", "Segment coverage or physical .rdmpart length does not match the expected total.");

        string? computed = null;
        if (expectation is not null)
        {
            computed = await ComputeHashAsync(part, expectation.Algorithm, ct).ConfigureAwait(false);
            if (!FixedTimeHexEquals(computed, expectation.ExpectedHex))
                return Fail("ERR_HASH_MISMATCH", $"Hash mismatch. expected={expectation.ExpectedHex}, computed={computed}", computed);
        }

        var motw = await _motw.WriteInternetZoneAsync(part, sourceUrl, null, ct).ConfigureAwait(false);
        if (motw.Status == MotwWriteStatus.Failed)
            return Fail("ERR_MOTW_WRITE_FAILED", "Mark-of-the-Web could not be written to the staged file.", computed, motw.Status);

        var finalPath = ResolveCollision(destination, collisionPolicy);
        ct.ThrowIfCancellationRequested();
        if (string.Equals(Path.GetFullPath(allowedSourceRootDir), Path.GetFullPath(allowedDestinationRootDir),
                StringComparison.OrdinalIgnoreCase))
        {
            _guard.SafeAtomicMove(allowedSourceRootDir, part, finalPath,
                collisionPolicy == DestinationCollisionPolicy.Overwrite);
        }
        else
        {
            _guard.AssertNoReparsePointsInPath(allowedSourceRootDir, part);
            _guard.AssertNoReparsePointsInPath(allowedDestinationRootDir, finalPath);
            File.Move(part, finalPath, collisionPolicy == DestinationCollisionPolicy.Overwrite);
        }
        return new FinalizationResult(true, finalPath, computed, motw.Status, null, null);
    }

    public Task<FinalizationResult> FinalizeCompletedFileAsync(
        string allowedRootDir,
        string completedFilePath,
        string destinationFilePath,
        long totalBytes,
        IntegrityExpectation? expectation = null,
        Uri? sourceUrl = null,
        DestinationCollisionPolicy collisionPolicy = DestinationCollisionPolicy.AutoRename,
        CancellationToken ct = default)
    {
        if (totalBytes <= 0)
            return Task.FromResult(Fail("ERR_CORRUPT_SEGMENTS", "Completed file length must be positive."));
        var coverage = new[] { new SegmentSnapshot(0, 0, totalBytes - 1, totalBytes) };
        return FinalizeAsync(allowedRootDir, completedFilePath, destinationFilePath, totalBytes,
            coverage, expectation, sourceUrl, collisionPolicy, ct);
    }

    public Task<FinalizationResult> FinalizeCompletedFileAsync(
        string allowedSourceRootDir,
        string allowedDestinationRootDir,
        string completedFilePath,
        string destinationFilePath,
        long totalBytes,
        IntegrityExpectation? expectation = null,
        Uri? sourceUrl = null,
        DestinationCollisionPolicy collisionPolicy = DestinationCollisionPolicy.AutoRename,
        CancellationToken ct = default)
    {
        if (totalBytes <= 0)
            return Task.FromResult(Fail("ERR_CORRUPT_SEGMENTS", "Completed file length must be positive."));
        var coverage = new[] { new SegmentSnapshot(0, 0, totalBytes - 1, totalBytes) };
        return FinalizeCoreAsync(allowedSourceRootDir, allowedDestinationRootDir, completedFilePath,
            destinationFilePath, totalBytes, coverage, expectation, sourceUrl, collisionPolicy, ct);
    }

    private static bool HasFullCoverage(long totalBytes, IReadOnlyList<SegmentSnapshot> segments)
    {
        if (totalBytes <= 0) return segments.Count >= 1;
        var cursor = 0L;
        foreach (var s in segments.OrderBy(s => s.StartOffset))
        {
            if (s.StartOffset != cursor || s.ConfirmedOffset <= s.EndOffset) return false;
            cursor = s.EndOffset + 1;
        }
        return cursor == totalBytes;
    }

    private static async Task<string> ComputeHashAsync(string path, HashAlgorithmKind kind, CancellationToken ct)
    {
        using var hash = kind switch
        {
            HashAlgorithmKind.Sha512 => IncrementalHash.CreateHash(HashAlgorithmName.SHA512),
            HashAlgorithmKind.Md5 => IncrementalHash.CreateHash(HashAlgorithmName.MD5),
            _ => IncrementalHash.CreateHash(HashAlgorithmName.SHA256)
        };
        var buffer = ArrayPool<byte>.Shared.Rent(HashBufferBytes);
        try
        {
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, HashBufferBytes, FileOptions.Asynchronous);
            int read;
            while ((read = await fs.ReadAsync(buffer.AsMemory(0, HashBufferBytes), ct).ConfigureAwait(false)) > 0)
                hash.AppendData(buffer, 0, read);
            return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static bool FixedTimeHexEquals(string computed, string expected)
    {
        if (string.IsNullOrWhiteSpace(expected) || computed.Length != expected.Length) return false;
        return CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.ASCII.GetBytes(computed.ToLowerInvariant()),
            System.Text.Encoding.ASCII.GetBytes(expected.ToLowerInvariant()));
    }

    private static string ResolveCollision(string destination, DestinationCollisionPolicy policy)
    {
        if (!File.Exists(destination)) return destination;
        switch (policy)
        {
            case DestinationCollisionPolicy.FailIfExists:
                throw new IOException($"Destination already exists: {destination}");
            case DestinationCollisionPolicy.Overwrite:
                return destination;
            default:
                var dir = Path.GetDirectoryName(destination)!;
                var stem = Path.GetFileNameWithoutExtension(destination);
                var ext = Path.GetExtension(destination);
                for (var i = 1; i < 10_000; i++)
                {
                    var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
                    if (!File.Exists(candidate)) return candidate;
                }
                throw new IOException("Could not find a free auto-rename slot.");
        }
    }

    private static FinalizationResult Fail(string code, string reason, string? hash = null,
        MotwWriteStatus motw = MotwWriteStatus.Failed)
        => new(false, null, hash, motw, code, reason);
}
