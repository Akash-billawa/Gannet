using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.45 (Feature F4 / A4, spec page 17): pins the BitTorrent v2-only
// detection contract - pure v2 .torrent/magnets are refused with the exact
// spec message; hybrid v1+v2 artifacts are fully supported.
public sealed class BitTorrentV2DetectionTests
{
    private const string BtihHex = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"; // 40 hex
    private static readonly string Btmh = "1220" + new string('b', 64);      // sha2-256 multihash

    private static byte[] Bencode(object value)
    {
        using var ms = new MemoryStream();
        WriteBencode(ms, value);
        return ms.ToArray();
    }

    private static void WriteBencode(Stream s, object? value)
    {
        switch (value)
        {
            case null:
                throw new InvalidOperationException("null bencode value");
            case string text:
                WriteString(s, Encoding.UTF8.GetBytes(text));
                break;
            case byte[] bytes:
                WriteString(s, bytes);
                break;
            case long number:
                s.WriteByte((byte)'i');
                s.Write(Encoding.ASCII.GetBytes(number.ToString()));
                s.WriteByte((byte)'e');
                break;
            case int number:
                WriteBencode(s, (long)number);
                break;
            case IReadOnlyList<object> list:
            {
                s.WriteByte((byte)'l');
                foreach (var item in list) WriteBencode(s, item);
                s.WriteByte((byte)'e');
                break;
            }
            case Dictionary<string, object> dict:
            {
                s.WriteByte((byte)'d');
                foreach (var (key, item) in dict.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    WriteString(s, Encoding.UTF8.GetBytes(key));
                    WriteBencode(s, item);
                }
                s.WriteByte((byte)'e');
                break;
            }
            default:
                throw new InvalidOperationException($"unsupported bencode type {value.GetType().Name}");
        }
    }

    private static void WriteString(Stream s, byte[] bytes)
    {
        s.Write(Encoding.ASCII.GetBytes(bytes.Length.ToString()));
        s.WriteByte((byte)':');
        s.Write(bytes);
    }

    private static byte[] V2OnlyTorrentBytes() => Bencode(new Dictionary<string, object>
    {
        ["announce"] = "http://127.0.0.1:18999/announce",
        ["info"] = new Dictionary<string, object>
        {
            ["meta version"] = 2L,
            ["name"] = "gannet-v2-only.bin",
            ["file tree"] = new Dictionary<string, object>
            {
                ["."] = new Dictionary<string, object>
                {
                    ["length"] = 16384L,
                    ["pieces root"] = new byte[32],
                },
            },
        },
    });

    private static byte[] V2OnlyTorrentWithEmptyPiecesBytes() => Bencode(new Dictionary<string, object>
    {
        ["announce"] = "http://127.0.0.1:18999/announce",
        ["info"] = new Dictionary<string, object>
        {
            ["meta version"] = 2L,
            ["name"] = "gannet-v2-only.bin",
            ["length"] = 16384L,
            ["piece length"] = 16384L,
            ["pieces"] = Array.Empty<byte>(),
            ["file tree"] = new Dictionary<string, object>(),
        },
    });

    private static byte[] HybridTorrentBytes() => Bencode(new Dictionary<string, object>
    {
        ["announce"] = "http://127.0.0.1:18999/announce",
        ["info"] = new Dictionary<string, object>
        {
            ["meta version"] = 2L,
            ["name"] = "hybrid.bin",
            ["length"] = 16384L,
            ["piece length"] = 16384L,
            ["pieces"] = new byte[20], // one valid SHA-1 piece digest
            ["file tree"] = new Dictionary<string, object>(),
        },
    });

    [Fact]
    public void PureV2_TorrentWithoutPieces_IsRefusedWithExactSpecMessage()
    {
        var result = TorrentPreview.Parse(V2OnlyTorrentBytes());

        Assert.False(result.Available);
        Assert.Contains("Not supported by the download engine", result.Error);
    }

    [Fact]
    public void PureV2_TorrentWithEmptyPieces_IsRefused()
    {
        var result = TorrentPreview.Parse(V2OnlyTorrentWithEmptyPiecesBytes());

        Assert.False(result.Available);
        Assert.Contains("Not supported by the download engine", result.Error);
    }

    [Fact]
    public void HybridV1V2_Torrent_IsAcceptedAndParsedCleanly()
    {
        var result = TorrentPreview.Parse(HybridTorrentBytes());

        Assert.True(result.Available);
        Assert.Single(result.Files);
        Assert.Equal("hybrid.bin", result.Name);
        Assert.Equal(16384, result.TotalSize);
    }

    [Fact]
    public void V2OnlyMagnet_IsDetected()
    {
        var magnet = $"magnet:?xt=urn:btmh:{Btmh}&dn=v2only-magnet";

        Assert.True(BitTorrentV2Detector.IsV2OnlyMagnet(magnet));
    }

    [Fact]
    public void IndexedV2OnlyMagnet_IsDetected()
    {
        var indexed = $"magnet:?xt.1=urn:btmh:{Btmh}&dn=v2only-magnet";
        var multi = $"magnet:?xt.2=urn:btmh:{Btmh}&xt.3=urn:btmh:{Btmh}&dn=v2only-magnet";

        Assert.True(BitTorrentV2Detector.IsV2OnlyMagnet(indexed));
        Assert.True(BitTorrentV2Detector.IsV2OnlyMagnet(multi));
    }

    [Fact]
    public void HybridMagnet_IsNotV2Only_btihExtractorWorksInEitherOrder()
    {
        var btmhFirst = $"magnet:?xt=urn:btmh:{Btmh}&xt=urn:btih:{BtihHex}&dn=hybrid";
        var btihFirst = $"magnet:?xt=urn:btih:{BtihHex}&xt=urn:btmh:{Btmh}&dn=hybrid";

        Assert.False(BitTorrentV2Detector.IsV2OnlyMagnet(btmhFirst));
        Assert.False(BitTorrentV2Detector.IsV2OnlyMagnet(btihFirst));
        Assert.True(MagnetLink.TryParse(btmhFirst, out var info1, out _));
        Assert.True(MagnetLink.TryParse(btihFirst, out var info2, out _));
        Assert.Equal(BtihHex, info1.InfoHash);
        Assert.Equal(BtihHex, info2.InfoHash);
    }

    [Fact]
    public void V2Detection_IsCaseInsensitive()
    {
        var magnet = $"magnet:?XT=URN:BTMH:{Btmh}&dn=v2only-magnet";

        Assert.True(BitTorrentV2Detector.IsV2OnlyMagnet(magnet));
    }

    [Fact]
    public void MagnetWithOnlyTrackerAndNoXt_IsNotV2Only()
    {
        Assert.False(BitTorrentV2Detector.IsV2OnlyMagnet("magnet:?tr=http%3A%2F%2F127.0.0.1%3A18999%2Fannounce"));
    }
}
