using System.Security.Cryptography;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class TorrentPayloadGuardTests
{
    private const long Size = 1_000_000;
    private const long Piece = 256 * 1024;

    [Theory]
    // -1 in the fixture means "unknown size on disk" (null in the guard API).
    [InlineData(false, false, -1, TorrentTargetDecision.KeepForAria2)]     // fresh destination
    [InlineData(true, true, 500, TorrentTargetDecision.KeepForAria2)]     // .aria2 resume state kept
    [InlineData(true, false, 123, TorrentTargetDecision.StepAside)]       // foreign, wrong length
    [InlineData(true, false, 1_000_000, TorrentTargetDecision.VerifyCompleteCandidate)] // right length + verifiable
    public void Decision_Table(bool exists, bool control, long size, TorrentTargetDecision expected)
        => Assert.Equal(expected, TorrentPayloadGuard.DecideTarget(
            exists, control, size < 0 ? null : size, Size, piecesVerifiable: true));

    [Fact]
    public void RightLength_WithoutPieceData_KeepsForAria2HashCheck()
        => Assert.Equal(TorrentTargetDecision.KeepForAria2,
            TorrentPayloadGuard.DecideTarget(true, false, Size, Size, piecesVerifiable: false));

    [Fact]
    public void UnknownSize_StepsAside()
        => Assert.Equal(TorrentTargetDecision.StepAside,
            TorrentPayloadGuard.DecideTarget(true, false, null, Size, piecesVerifiable: true));

    [Fact]
    public void VerifySingleFile_AcceptsHashMatchingPayload()
    {
        var path = TempFile();
        try
        {
            var payload = new byte[600_000];
            new Random(7).NextBytes(payload);
            File.WriteAllBytes(path, payload);
            var pieces = ComputePieces(payload);

            Assert.True(TorrentPayloadGuard.VerifySingleFile(path, pieces, 256 * 1024, payload.Length));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void VerifySingleFile_RejectsCorruptedPayload()
    {
        var path = TempFile();
        try
        {
            var payload = new byte[600_000];
            new Random(7).NextBytes(payload);
            var corrupted = (byte[])payload.Clone();
            corrupted[123_456] ^= 0xFF; // flip a byte inside piece 0
            File.WriteAllBytes(path, corrupted);
            var pieces = ComputePieces(payload);

            Assert.False(TorrentPayloadGuard.VerifySingleFile(path, pieces, 256 * 1024, payload.Length));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void VerifySingleFile_RejectsTruncatedPayload()
    {
        var path = TempFile();
        try
        {
            var payload = new byte[600_000];
            new Random(7).NextBytes(payload);
            File.WriteAllBytes(path, payload.AsSpan(0, payload.Length - 3).ToArray());
            var pieces = ComputePieces(payload);

            Assert.False(TorrentPayloadGuard.VerifySingleFile(path, pieces, 256 * 1024, payload.Length));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void VerifySingleFile_RejectsLengthMismatchEvenWithValidPieces()
    {
        var path = TempFile();
        try
        {
            var payload = new byte[600_000];
            new Random(7).NextBytes(payload);
            File.WriteAllBytes(path, payload);
            var pieces = ComputePieces(payload);

            Assert.False(TorrentPayloadGuard.VerifySingleFile(path, pieces, 256 * 1024, payload.Length + 1));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void VerifySingleFile_RejectsBadPieceCount()
    {
        var path = TempFile();
        try
        {
            var payload = new byte[600_000];
            new Random(7).NextBytes(payload);
            File.WriteAllBytes(path, payload);
            // One SHA1 blob per piece; a short pieces array cannot describe this payload.
            var pieces = new byte[20];
            Assert.False(TorrentPayloadGuard.VerifySingleFile(path, pieces, 256 * 1024, payload.Length));
        }
        finally { File.Delete(path); }
    }

    private static byte[] ComputePieces(byte[] payload)
    {
        var pieces = new List<byte>();
        for (var offset = 0; offset < payload.Length; offset += (int)Piece)
        {
            var take = Math.Min((int)Piece, payload.Length - offset);
            pieces.AddRange(SHA1.HashData(payload.AsSpan(offset, take)));
        }
        return pieces.ToArray();
    }

    private static string TempFile() =>
        Path.Combine(Path.GetTempPath(), $"gannet-guard-{Guid.NewGuid():N}.bin");
}
