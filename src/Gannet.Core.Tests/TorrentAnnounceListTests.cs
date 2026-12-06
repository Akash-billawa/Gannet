using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

// AT-10 (D-010): multi-tier announce-list (BEP 12) order must survive Gannet's
// metadata handling deterministically, and Settings-side tracker text must
// normalize to an order-preserving, case-insensitively deduplicated list with
// malformed lines surfaced instead of silently dropped.
public sealed class TorrentAnnounceListTests
{
    private static byte[] Bencode(object node)
    {
        using var ms = new MemoryStream();
        WriteBencode(ms, node);
        return ms.ToArray();

        static void WriteBencode(MemoryStream ms, object value)
        {
            switch (value)
            {
                case string s:
                    var bytes = Encoding.UTF8.GetBytes(s);
                    ms.Write(Encoding.UTF8.GetBytes($"{bytes.Length}:"));
                    ms.Write(bytes);
                    break;
                case long n:
                    ms.Write(Encoding.UTF8.GetBytes($"i{n}e"));
                    break;
                case byte[] b:
                    ms.Write(Encoding.UTF8.GetBytes($"{b.Length}:"));
                    ms.Write(b);
                    break;
                case List<object> list:
                    ms.WriteByte((byte)'l');
                    foreach (var item in list) WriteBencode(ms, item);
                    ms.WriteByte((byte)'e');
                    break;
                case Dictionary<string, object> dict:
                    ms.WriteByte((byte)'d');
                    foreach (var key in dict.Keys.OrderBy(k => k, StringComparer.Ordinal))
                    {
                        WriteBencode(ms, key);
                        WriteBencode(ms, dict[key]);
                    }
                    ms.WriteByte((byte)'e');
                    break;
                default:
                    throw new InvalidOperationException("unsupported bencode node " + value.GetType());
            }
        }
    }

    private static byte[] MultitierTorrent()
    {
        return Bencode(new Dictionary<string, object>
        {
            ["announce"] = "http://127.0.0.1:18999/announce",
            ["announce-list"] = new List<object>
            {
                new List<object> { "udp://tracker1.invalid/announce", "udp://tracker2.invalid/announce" },
                new List<object> { "https://tracker3.invalid/announce" },
                new List<object> { "http://127.0.0.1:18999/announce" }
            },
            ["info"] = new Dictionary<string, object>
            {
                ["length"] = 65536L,
                ["name"] = "gannet-test-multitier.bin",
                ["piece length"] = 16384L,
                ["pieces"] = new byte[20 * 4]
            }
        });
    }

    private static byte[] PrivateMultitierTorrent()
    {
        return Bencode(new Dictionary<string, object>
        {
            ["announce"] = "udp://tracker1.invalid/announce",
            ["announce-list"] = new List<object>
            {
                new List<object> { "udp://tracker1.invalid/announce" },
                new List<object> { "udp://tracker2.invalid/private-announce" }
            },
            ["info"] = new Dictionary<string, object>
            {
                ["length"] = 4096L,
                ["name"] = "gannet-test-private-multitier.bin",
                ["piece length"] = 16384L,
                ["pieces"] = new byte[20],
                ["private"] = 1L
            }
        });
    }

    [Fact]
    public void Parse_MultiTierAnnounceList_PreservesTierOrderAndIntraTierOrder()
    {
        var result = TorrentPreview.Parse(MultitierTorrent());

        Assert.True(result.Available, result.Error);
        Assert.Equal(new[] { "http://127.0.0.1:18999/announce" }, new[] { result.Announce! });

        Assert.Equal(3, result.AnnounceList.Count);
        Assert.Equal(new[] { "udp://tracker1.invalid/announce", "udp://tracker2.invalid/announce" }, result.AnnounceList[0]);
        Assert.Equal(new[] { "https://tracker3.invalid/announce" }, result.AnnounceList[1]);
        Assert.Equal(new[] { "http://127.0.0.1:18999/announce" }, result.AnnounceList[2]);
    }

    [Fact]
    public void Parse_PrivateMultitierAnnounceList_PreservesTiersAndPrivateFlag()
    {
        var result = TorrentPreview.Parse(PrivateMultitierTorrent());

        Assert.True(result.Available, result.Error);
        Assert.True(result.Private);
        Assert.Equal(2, result.AnnounceList.Count);
        Assert.Equal(new[] { "udp://tracker1.invalid/announce" }, result.AnnounceList[0]);
        Assert.Equal(new[] { "udp://tracker2.invalid/private-announce" }, result.AnnounceList[1]);
    }

    [Fact]
    public void Merge_PreservesOrderAndDeduplicatesAcrossSources()
    {
        var merged = TorrentTrackers.Merge(
            new[] { "udp://a.example/announce", "udp://b.example/announce" },
            new[] { "udp://c.example/announce", "UDP://A.EXAMPLE/ANNOUNCE" });

        Assert.Equal(new[]
        {
            "udp://a.example/announce",
            "udp://b.example/announce",
            "udp://c.example/announce"
        }, merged);
    }

    [Fact]
    public void NormalizeBlock_DeduplicatesCaseInsensitivelyPreservingFirstSeenOrder()
    {
        var text = "HTTP://127.0.0.1:18999/announce\n"
                 + "udp://tracker.opentrackr.org:1337/announce\n"
                 + "http://127.0.0.1:18999/announce\n"
                 + "HTTP://127.0.0.1:18999/ANNOUNCE\n";

        var (normalized, invalid) = TorrentTrackers.NormalizeBlock(text);

        Assert.Empty(invalid);
        Assert.Equal(new[]
        {
            "HTTP://127.0.0.1:18999/announce",
            "udp://tracker.opentrackr.org:1337/announce"
        }, normalized);
    }

    [Fact]
    public void NormalizeBlock_SeparatesInvalidLinesAndCommasAreTolerated()
    {
        var text = "ftp://bad.example/announce,\nhttp://ok.example/announce,,\nnot-a-url";

        var (normalized, invalid) = TorrentTrackers.NormalizeBlock(text);

        Assert.Equal(new[] { "http://ok.example/announce" }, normalized);
        Assert.Equal(new[] { "ftp://bad.example/announce", "not-a-url" }, invalid);
    }

    [Fact]
    public void NormalizeBlock_EmptyInput_ClearsCleanly()
    {
        var (normalized, invalid) = TorrentTrackers.NormalizeBlock("");
        Assert.Empty(normalized);
        Assert.Empty(invalid);

        var (nullNormalized, nullInvalid) = TorrentTrackers.NormalizeBlock(null);
        Assert.Empty(nullNormalized);
        Assert.Empty(nullInvalid);
    }
}
