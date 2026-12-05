using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.37 (AT-14 / Phase 2 decision record): the AT-14 note says the
// swarm-cache .torrent copies "still carry announce-list verbatim". The
// architectural fact that note hinges on is pinned here: announce and
// announce-list are TOP-LEVEL bencoded dictionary keys OUTSIDE the info
// dictionary, and the infohash is the SHA-1 of the bencoded info bytes only.
// Stripping the top-level tracker keys therefore can NEVER change the
// infohash - the info dictionary is never touched either way.
//
// Decision (documented in HANDOFF-task-0.37.md / RELEASE-CHECKLIST AT-14):
// Gannet does NOT scrub announce/announce-list from its descriptors, because
// aria2 requires the complete metainfo for the payload job to reach the
// swarm and for resume to re-add the descriptor after a restart - scrubbing
// would silently break BitTorrent announce. At rest the descriptor is
// whole-file DPAPI-protected (gannet-descriptor-v1 marker, TASK 0.16 / D-029),
// which is the actual confidentiality control for the "verbatim" content.
// These tests pin the boundary so it cannot regress by accident.
public sealed class TorrentDescriptorHygieneTests
{
    [Fact]
    public void InfohashIsStableWhenTopLevelTrackerKeysAreStripped()
    {
        var info = InfoDict();
        var full = Bencode(new Dictionary<string, object>
        {
            ["announce"] = "http://127.0.0.1:18999/announce?passkey=SECRET_TOKEN_037",
            ["creationDate"] = 1762963200,
            ["info"] = info
        });
        var scrubbed = Bencode(new Dictionary<string, object>
        {
            ["info"] = info // announce + announce-list only - the keys AT-14 cares about
        });

        // Sanity: the raw bytes differ exactly by the tracker keys.
        Assert.Contains("SECRET_TOKEN_037", Encoding.ASCII.GetString(full));
        Assert.DoesNotContain("SECRET_TOKEN_037", Encoding.ASCII.GetString(scrubbed));

        var parsedFull = TorrentPreview.Parse(full);
        var parsedScrubbed = TorrentPreview.Parse(scrubbed);

        Assert.True(parsedFull.Available, parsedFull.Error);
        Assert.True(parsedScrubbed.Available, parsedScrubbed.Error);

        // The claim the AT-14 caveat hinges on: infohash identical.
        Assert.Equal(parsedFull.InfoHashHex, parsedScrubbed.InfoHashHex);
        Assert.Equal(parsedFull.Name, parsedScrubbed.Name);
        Assert.Equal(parsedFull.TotalSize, parsedScrubbed.TotalSize);
        Assert.Equal(parsedFull.Private, parsedScrubbed.Private);
    }

    [Fact]
    public void InfoDictionaryBytesAreNeverAlteredByTopLevelScrubbing()
    {
        var info = InfoDict();
        var bytes = Bencode(info);
        var direct = Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant();

        var withTrackers = Bencode(new Dictionary<string, object>
        {
            ["announce"] = "http://127.0.0.1:18999/announce?passkey=SECRET_TOKEN_037",
            ["creationDate"] = 1762963200,
            ["created by"] = "Gannet tests",
            ["info"] = info
        });

        var parsed = TorrentPreview.Parse(withTrackers);
        Assert.True(parsed.Available, parsed.Error);
        Assert.Equal(direct, parsed.InfoHashHex, ignoreCase: true);
    }

    [Fact]
    public void MultiTierAnnounceListStillRoundTripsIntoParsedOutput()
    {
        var info = InfoDict();
        var full = Bencode(new Dictionary<string, object>
        {
            ["announce"] = "http://127.0.0.1:18999/announce?passkey=SECRET_TOKEN_037",
            ["announce-list"] = new List<object>
            {
                new List<object> { "http://127.0.0.1:18999/announce?passkey=SECRET_TOKEN_037" },
                new List<object> { "http://tracker-two.example.com/announce?passkey=SECRET_TOKEN_037", "https://tracker-three.example.com/announce" }
            },
            ["info"] = info
        });

        var parsed = TorrentPreview.Parse(full);
        Assert.True(parsed.Available, parsed.Error);
        Assert.Equal("http://127.0.0.1:18999/announce?passkey=SECRET_TOKEN_037", parsed.Announce);
        Assert.Equal(2, parsed.AnnounceList.Count);
        Assert.Equal(2, parsed.AnnounceList[1].Count);
        Assert.Equal("https://tracker-three.example.com/announce", parsed.AnnounceList[1][1]);
    }

    private static Dictionary<string, object> InfoDict()
    {
        // 64 KiB member with 4 pieces (SHA-1 of zero-filled piece blobs is fine
        // for parser purposes - the preview does not need real piece data).
        return new Dictionary<string, object>
        {
            ["length"] = 65536,
            ["name"] = "gannet-at14-hygiene.bin",
            ["piece length"] = 16384,
            ["pieces"] = new byte[80]
        };
    }

    private static byte[] Bencode(object value)
    {
        using var ms = new MemoryStream();
        Write(ms, value);
        return ms.ToArray();
    }

    private static void Write(MemoryStream ms, object value)
    {
        switch (value)
        {
            case string s:
                var utf8 = Encoding.UTF8.GetBytes(s);
                WriteRaw(ms, Encoding.ASCII.GetBytes($"{utf8.Length}:"));
                ms.Write(utf8, 0, utf8.Length);
                break;
            case byte[] bytes:
                WriteRaw(ms, Encoding.ASCII.GetBytes($"{bytes.Length}:"));
                ms.Write(bytes, 0, bytes.Length);
                break;
            case int i:
                WriteRaw(ms, Encoding.ASCII.GetBytes($"i{i}e"));
                break;
            case Dictionary<string, object> dict:
                ms.WriteByte((byte)'d');
                foreach (var kv in dict.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    Write(ms, kv.Key);
                    Write(ms, kv.Value);
                }
                ms.WriteByte((byte)'e');
                break;
            case IEnumerable<object> list:
                ms.WriteByte((byte)'l');
                foreach (var item in list)
                {
                    Write(ms, item);
                }
                ms.WriteByte((byte)'e');
                break;
            default:
                throw new NotSupportedException($"Bencode: unsupported {value.GetType().Name}");
        }
    }

    private static void WriteRaw(MemoryStream ms, byte[] bytes) => ms.Write(bytes, 0, bytes.Length);
}
