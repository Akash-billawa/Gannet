using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.4 / D-014 - the engine-backed magnet metadata probe must not hand one
// torrent's file list to another's dialog. PickMetadataArtifact is the guard:
// only a brand-new or timestamp-refreshed artifact is accepted; ambiguity is
// refused (null), never guessed.
public sealed class MagnetMetadataProbeArtifactTests : IDisposable
{
    private readonly string _dir;

    public MagnetMetadataProbeArtifactTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "mprobe-artifact-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private string Touch(string name, DateTime mtimeUtc)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, "fake");
        File.SetLastWriteTimeUtc(path, mtimeUtc);
        return path;
    }

    [Fact]
    public void EmptyCache_ArtifactAppearing_IsReturned()
    {
        var created = Touch("abc.torrent", DateTime.UtcNow);
        var pick = MagnetMetadataProbe.PickMetadataArtifact(_dir, new Dictionary<string, DateTime>());
        Assert.Equal(created, pick);
    }

    // Reproduces D-014 exactly: a cache already filled with other torrents and
    // nothing written by this probe must NOT yield a file - the dialog would
    // otherwise show (and mis-select) another torrent's contents.
    [Fact]
    public void StaleCache_NothingRefreshed_RefusesToGuess()
    {
        var past = DateTime.UtcNow.AddDays(-3);
        var a = Touch("aaaa.torrent", past);
        var b = Touch("bbbb.torrent", past);
        var before = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase)
        {
            [a] = past,
            [b] = past
        };

        Assert.Null(MagnetMetadataProbe.PickMetadataArtifact(_dir, before));
    }

    [Fact]
    public void StaleCache_OnlyTheObservedArtifactIsReturned()
    {
        var past = DateTime.UtcNow.AddDays(-3);
        var multi = Touch("5ac76aeb.torrent", past);
        var single = Touch("a9615fdc.torrent", past);
        var refreshed = Touch("5bda1818.torrent", DateTime.UtcNow);
        var before = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase)
        {
            [multi] = past,
            [single] = past,
            [refreshed] = past // existed, but this probe refreshed the write
        };

        Assert.Equal(refreshed, MagnetMetadataProbe.PickMetadataArtifact(_dir, before));
    }

    [Fact]
    public void StaleCache_NewArtifactWinsEvenWhenOlderEntriesExist()
    {
        var past = DateTime.UtcNow.AddDays(-3);
        var old1 = Touch("5ac76aeb.torrent", past);
        var old2 = Touch("a9615fdc.torrent", past);
        var fresh = Touch("dd3e2370.torrent", DateTime.UtcNow); // private fixture
        var before = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase)
        {
            [old1] = past,
            [old2] = past
        };

        Assert.Equal(fresh, MagnetMetadataProbe.PickMetadataArtifact(_dir, before));
    }

    [Fact]
    public void MultipleRefreshedArtifacts_NewestWriteWins()
    {
        var past = DateTime.UtcNow.AddDays(-3);
        var multi = Touch("5ac76aeb.torrent", DateTime.UtcNow.AddSeconds(-2));
        var fresh = Touch("5bda1818.torrent", DateTime.UtcNow);
        var before = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase)
        {
            [multi] = past,
            [fresh] = past
        };

        Assert.Equal(fresh, MagnetMetadataProbe.PickMetadataArtifact(_dir, before));
    }

    [Fact]
    public void DirectoryWithoutTorrents_ReturnsNull()
    {
        Assert.Null(MagnetMetadataProbe.PickMetadataArtifact(_dir, new Dictionary<string, DateTime>()));
    }

    // D-032 — a protected cache descriptor for the requested infohash must be
    // decoded through the authenticated path (never parsed raw), and only
    // when it validates.
    private static string Bin(string s) => s.Length + ":" + s;

    private static byte[] SampleTorrentBytes(out string infoHashHex)
    {
        var pieces = new string('A', 20); // 20 raw bytes stand in for a piece hash
        var infoDict = "d"
            + Bin("length") + "i4e"
            + Bin("name") + Bin("blob")
            + Bin("piece length") + "i16384e"
            + Bin("pieces") + "20:" + pieces
            + "e";
        // TorrentPreview derives InfoHashHex from the raw info-dict bytes;
        // hash exactly those bytes here (SHA-1, matching BitTorrent).
        var dictBytes = System.Text.Encoding.ASCII.GetBytes(infoDict);
        infoHashHex = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(dictBytes)).ToLowerInvariant();
        const string announce = "http://127.0.0.1:18904/announce?passkey=SYNTHETIC-PASSKEY-D030-query-test";
        var top = "d" + Bin("announce") + Bin(announce) + Bin("info") + infoDict + "e";
        return System.Text.Encoding.ASCII.GetBytes(top);
    }

    private string WriteProtected(string infoHashHex, byte[] bytes)
    {
        var path = Path.Combine(_dir, infoHashHex + ".torrent");
        TorrentDescriptorStore.WriteAbsolute(path, bytes);
        return path;
    }

    [Fact]
    public void D032_ProtectedArtifact_IsAcceptedWhenInfohashMatches()
    {
        var bytes = SampleTorrentBytes(out var hash);
        WriteProtected(hash, bytes);
        var magnet = $"magnet:?xt=urn:btih:{hash}&tr=http%3A%2F%2F127.0.0.1%3A18904%2Fannounce%3Fpasskey%3DSYNTHETIC-PASSKEY-D030-query-test";

        var decoded = MagnetMetadataProbe.TryReadCachedArtifact(_dir, magnet);

        Assert.NotNull(decoded);
        Assert.Equal(bytes, decoded);
    }

    [Fact]
    public void D032_ProtectedArtifact_WrongInfohash_IsRejected()
    {
        var bytes = SampleTorrentBytes(out var hash);
        WriteProtected(hash, bytes);
        // Same fixture, deliberately wrong requested infohash.
        const string wrongHash = "0000000000000000000000000000000000000000";
        var magnet = $"magnet:?xt=urn:btih:{wrongHash}";

        Assert.Null(MagnetMetadataProbe.TryReadCachedArtifact(_dir, magnet));
    }

    [Fact]
    public void D032_ProtectedArtifact_GarbageBytes_AreRejected()
    {
        const string hash = "5b5b5b5b5b5b5b5b5b5b5b5b5b5b5b5b5b5b5b5b";
        WriteProtected(hash, new byte[] { 0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0xff, 0xfe });

        var magnet = $"magnet:?xt=urn:btih:{hash}";

        // Protected write happened, but the payload is not a parseable
        // torrent: fail closed.
        Assert.Null(MagnetMetadataProbe.TryReadCachedArtifact(_dir, magnet));
    }

    [Fact]
    public void D032_ProtectedArtifact_FilenameContentsMismatch_IsRejected()
    {
        var bytes = SampleTorrentBytes(out var contentsHash);
        // Filename claims one infohash; contents decode to another -> reject.
        const string filenameHash = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        WriteProtected(filenameHash, bytes);

        var magnet = $"magnet:?xt=urn:btih:{filenameHash}";

        Assert.Null(MagnetMetadataProbe.TryReadCachedArtifact(_dir, magnet));
    }

    [Fact]
    public void D032_ProtectedArtifact_BytesArePreservedByteForByte()
    {
        var bytes = SampleTorrentBytes(out var hash);
        var path = WriteProtected(hash, bytes);
        var before = File.ReadAllBytes(path);
        var beforeHash = System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(before));

        var decoded = MagnetMetadataProbe.TryReadCachedArtifact(_dir, $"magnet:?xt=urn:btih:{hash}");

        Assert.NotNull(decoded);
        var after = File.ReadAllBytes(path);
        var afterHash = System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(after));
        Assert.Equal(beforeHash, afterHash); // D-029 descriptor untouched by reads.
    }

    [Fact]
    public void D032_ProtectedArtifact_InvalidPasskeyMagnet_StillValidatesDescriptor()
    {
        // Reusing cached metadata does not depend on the tracker query string;
        // the descriptor decode only validates the infohash. Tracker-carrying
        // semantics of the *download* handoff are covered by the live TEST H.
        var bytes = SampleTorrentBytes(out var hash);
        WriteProtected(hash, bytes);
        const string bareMagnet = "magnet:?xt=urn:btih:{0}";

        Assert.NotNull(MagnetMetadataProbe.TryReadCachedArtifact(_dir, string.Format(bareMagnet, hash)));
    }
}
