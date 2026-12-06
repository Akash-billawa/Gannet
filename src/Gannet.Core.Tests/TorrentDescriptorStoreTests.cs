using System.Security.Cryptography;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.11 (D-001): deterministic unit coverage for the durable descriptor
// sibling used by restore and re-download. App-level sidecar behavior is
// verified against the bundled binary with live isolated profiles; these
// tests pin the store contract the app depends on.
public sealed class TorrentDescriptorStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "d001-descriptor-" + Guid.NewGuid().ToString("N"));

    public TorrentDescriptorStoreTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private static byte[] MinimalTorrent()
    {
        // Bencode for a single-file torrent. Pieces is 20 bytes of 0x11.
        var info = System.Text.Encoding.ASCII.GetBytes(
            "d4:name7:fixture12:piece lengthi16384e6:pieces20:");
        var infoEnd = System.Text.Encoding.ASCII.GetBytes("6:lengthi1000ee");
        var pieces = new byte[20];
        for (var i = 0; i < pieces.Length; i++) pieces[i] = 0x11;
        var payload = new List<byte>();
        payload.AddRange(info);
        payload.AddRange(pieces);
        payload.AddRange(infoEnd);
        // full: d 8:announce 31:http://127.0.0.1:18999/announce 4:info <info> e
        var head = System.Text.Encoding.ASCII.GetBytes(
            "d8:announce31:http://127.0.0.1:18999/announce4:info");
        var tail = new byte[] { (byte)'e' };
        var result = new List<byte>(head.Length + payload.Count + 1);
        result.AddRange(head);
        result.AddRange(payload);
        result.AddRange(tail);
        return result.ToArray();
    }

    [Fact] // D001-03: cached metadata remains available after Write
    public void D001_CachedMetadata_SurvivesWriteRead()
    {
        var journal = Path.Combine(_root, "row.journal");
        var bytes = MinimalTorrent();

        TorrentDescriptorStore.Write(journal, bytes);

        var read = TorrentDescriptorStore.TryRead(journal, null);
        Assert.NotNull(read);
        Assert.Equal(bytes, read);
    }

    [Fact] // D001-04a: descriptor for a different infohash is refused
    public void D001_WrongInfoHash_Refused()
    {
        var journal = Path.Combine(_root, "row.journal");
        var bytes = MinimalTorrent();
        TorrentDescriptorStore.Write(journal, bytes);

        var wrong = new string('0', 40);
        var read = TorrentDescriptorStore.TryRead(journal, wrong);

        Assert.Null(read);
    }

    [Fact] // D001-04b: cached bytes are verified against the supplied expected infohash
    public void D001_MatchingInfoHash_Accepted()
    {
        var journal = Path.Combine(_root, "row.journal");
        var bytes = MinimalTorrent();
        var preview = TorrentPreview.Parse(bytes);
        Assert.True(preview.Available);

        TorrentDescriptorStore.Write(journal, bytes);

        var read = TorrentDescriptorStore.TryRead(journal, preview.InfoHashHex);
        Assert.NotNull(read);
        Assert.Equal(bytes, read);
    }

    [Fact] // D001-04c: corrupted metadata is rejected, never returned
    public void D001_CorruptedBytes_Rejected()
    {
        var journal = Path.Combine(_root, "row.journal");
        var bytes = MinimalTorrent();
        bytes[bytes.Length / 2] ^= 0x7F;
        TorrentDescriptorStore.Write(journal, bytes);

        var read = TorrentDescriptorStore.TryRead(journal, null);

        Assert.Null(read);
    }

    [Fact] // D001-04d: wrong-size descriptor is refused by the size cap
    public void D001_OversizedDescriptor_Refused()
    {
        var journal = Path.Combine(_root, "row.journal");
        var bytes = MinimalTorrent();
        // Write raw bytes past the cap directly; the Read path must refuse by size.
        File.WriteAllBytes(journal + ".torrent", new byte[TorrentPreview.MaxTorrentBytes + 1]);

        var read = TorrentDescriptorStore.TryRead(journal, null);

        Assert.Null(read);
    }

    [Fact] // D001-05 (store half): empty journal path is inert, never throws
    public void D001_EmptyJournalPath_IsInert()
    {
        TorrentDescriptorStore.Write("", MinimalTorrent());
        Assert.Null(TorrentDescriptorStore.TryRead("", null));
    }

    [Fact] // D001-18: cache is kept across adds, not consumed or deleted
    public void D001_MetadataRetained_Across_Repeats()
    {
        var journal = Path.Combine(_root, "row.journal");
        var bytes = MinimalTorrent();

        TorrentDescriptorStore.Write(journal, bytes);
        var first = TorrentDescriptorStore.TryRead(journal, null);
        // Second submit (e.g. re-download) overwrites identically.
        TorrentDescriptorStore.Write(journal, bytes);
        var second = TorrentDescriptorStore.TryRead(journal, null);

        Assert.NotNull(first);
        Assert.Equal(first, second);
        Assert.True(File.Exists(journal + ".torrent"),
            "sibling descriptor must be retained for reuse, not deleted");
    }
}
