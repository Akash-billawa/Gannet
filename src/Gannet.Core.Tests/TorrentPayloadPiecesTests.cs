using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

// D-031 (0-byte & restart matrix): a zero-byte payload carries an empty
// certificate-free piece grid - the piece proof is vacuous there. The
// adoption bar for a persisted completion fact must reduce to: every
// declared member exists at its declared (zero) length. A non-empty member
// with no digests stays NotVerifiable, and a partial selection is never
// verified against swarm digests.
public sealed class TorrentPayloadPiecesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gannet-test-pieces-" + Guid.NewGuid().ToString("N"));

    public TorrentPayloadPiecesTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private string RootFor(string name)
    {
        var dir = Path.Combine(_root, name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void ZeroByteSingleFile_WithEmptyPieces_VerifiesAsVerified()
    {
        var dir = RootFor("single");
        var target = Path.Combine(dir, "empty.bin");
        File.WriteAllBytes(target, Array.Empty<byte>());

        var files = new[] { new TorrentFileInfo { Index = 1, Path = "empty.bin", Length = 0 } };

        var result = TorrentPayloadPieces.VerifySelected(target, files, selectedFiles: null,
            pieces: Array.Empty<byte>(), pieceLength: 16384);

        Assert.Equal(TorrentPieceEvidence.Verified, result);
    }

    [Fact]
    public void ZeroByteSingleFile_WithMissingPiecesKey_VerifiesAsVerified()
    {
        var dir = RootFor("single-null");
        var target = Path.Combine(dir, "empty.bin");
        File.WriteAllBytes(target, Array.Empty<byte>());

        var files = new[] { new TorrentFileInfo { Index = 1, Path = "empty.bin", Length = 0 } };

        var result = TorrentPayloadPieces.VerifySelected(target, files, selectedFiles: null,
            pieces: null, pieceLength: 16384);

        Assert.Equal(TorrentPieceEvidence.Verified, result);
    }

    [Fact]
    public void ZeroByteMultiFile_WithEmptyPieces_VerifiesAsVerified()
    {
        var dir = RootFor("multi");
        var root = Path.Combine(dir, "mixed");
        Directory.CreateDirectory(Path.Combine(root, "sub"));
        File.WriteAllBytes(Path.Combine(root, "EMPTY.bin"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(root, "sub", "also-empty.bin"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(root, "third-empty.txt"), Array.Empty<byte>());

        var files = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "EMPTY.bin", Length = 0 },
            new TorrentFileInfo { Index = 2, Path = "sub/also-empty.bin", Length = 0 },
            new TorrentFileInfo { Index = 3, Path = "third-empty.txt", Length = 0 }
        };

        var result = TorrentPayloadPieces.VerifySelected(root, files, selectedFiles: null,
            pieces: Array.Empty<byte>(), pieceLength: 16384);

        Assert.Equal(TorrentPieceEvidence.Verified, result);
    }

    [Fact]
    public void ZeroByteMultiFile_MemberMissing_IsNotVerifiable()
    {
        var dir = RootFor("missing");
        var root = Path.Combine(dir, "mixed");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "EMPTY.bin"), Array.Empty<byte>());
        // sub/also-empty.bin deliberately absent

        var files = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "EMPTY.bin", Length = 0 },
            new TorrentFileInfo { Index = 2, Path = "sub/also-empty.bin", Length = 0 }
        };

        var result = TorrentPayloadPieces.VerifySelected(root, files, selectedFiles: null,
            pieces: Array.Empty<byte>(), pieceLength: 16384);

        Assert.Equal(TorrentPieceEvidence.NotVerifiable, result);
    }

    [Fact]
    public void ZeroByte_MemberWithOneByteUnexpected_IsNotVerifiable()
    {
        var dir = RootFor("nonzero");
        var target = Path.Combine(dir, "empty.bin");
        File.WriteAllBytes(target, new byte[] { 0x41 });

        var files = new[] { new TorrentFileInfo { Index = 1, Path = "empty.bin", Length = 0 } };

        var result = TorrentPayloadPieces.VerifySelected(target, files, selectedFiles: null,
            pieces: Array.Empty<byte>(), pieceLength: 16384);

        Assert.Equal(TorrentPieceEvidence.NotVerifiable, result);
    }

    [Fact]
    public void ZeroByte_PartialSelection_IsNotVerifiable()
    {
        var dir = RootFor("partial");
        var root = Path.Combine(dir, "mixed");
        Directory.CreateDirectory(root);
        File.WriteAllBytes(Path.Combine(root, "a.bin"), Array.Empty<byte>());
        File.WriteAllBytes(Path.Combine(root, "b.bin"), Array.Empty<byte>());

        var allFiles = new[]
        {
            new TorrentFileInfo { Index = 1, Path = "a.bin", Length = 0 },
            new TorrentFileInfo { Index = 2, Path = "b.bin", Length = 0 }
        };
        var selected = new[] { allFiles[0] };

        var result = TorrentPayloadPieces.VerifySelected(root, allFiles, selected,
            pieces: Array.Empty<byte>(), pieceLength: 16384);

        Assert.Equal(TorrentPieceEvidence.NotVerifiable, result);
    }

    [Fact]
    public void NonZeroPayload_PiecesMismatch_IsMismatch()
    {
        var dir = RootFor("mismatch");
        var target = Path.Combine(dir, "payload.bin");
        var data = new byte[16 * 1024];
        Random.Shared.NextBytes(data);
        File.WriteAllBytes(target, data);

        // One piece, digest deliberately wrong (never all zeroes).
        var wrong = SHA1.HashData(new byte[] { 0x7f, 0x11, 0xef, 0x5a });
        var pieces = new byte[20];
        wrong.CopyTo(pieces, 0);

        var files = new[] { new TorrentFileInfo { Index = 1, Path = "payload.bin", Length = data.Length } };

        var result = TorrentPayloadPieces.VerifySelected(target, files, selectedFiles: null,
            pieces: pieces, pieceLength: 16384);

        Assert.Equal(TorrentPieceEvidence.Mismatch, result);
    }

    [Fact]
    public void NonZeroPayload_PiecesMatch_IsVerified()
    {
        var dir = RootFor("match");
        var target = Path.Combine(dir, "payload.bin");
        var data = new byte[16 * 1024];
        Random.Shared.NextBytes(data);
        File.WriteAllBytes(target, data);

        var good = SHA1.HashData(data);
        var files = new[] { new TorrentFileInfo { Index = 1, Path = "payload.bin", Length = data.Length } };

        var result = TorrentPayloadPieces.VerifySelected(target, files, selectedFiles: null,
            pieces: good, pieceLength: 16384);

        Assert.Equal(TorrentPieceEvidence.Verified, result);
    }
}
