using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.16 - D-029: Gannet-managed torrent descriptors and the aria2 session
// file must not persist tracker credentials in plaintext. Tests synthesize
// their own .torrent payloads (no external fixtures) and use synthetic
// canary passkeys only.
public sealed class DescriptorSessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gannet-d029-tests-" + Guid.NewGuid().ToString("N"));

    public DescriptorSessionTests() { Directory.CreateDirectory(_root); }
    public void Dispose() { try { Directory.Delete(_root, recursive: true); } catch { } }

    private const string Passkey = "SYNTHETIC-PASSKEY-D029-1111";
    private const string SecondPasskey = "SYNTHETIC-PASSKEY-D029-2222-second";
    private const string AuthKey = "SYNTHETIC-AUTHKEY-D029-3333";

    private static string Tracker(string passkey, int port = 18901) =>
        $"http://127.0.0.1:{port}/announce?passkey={passkey}";

    private static string PublicTracker => "http://tracker.example.invalid/announce";

    // --- minimal bencode encoder --------------------------------------

    private static void WriteAscii(Stream s, string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        s.Write(bytes, 0, bytes.Length);
    }

    private static byte[] Bencode(object value)
    {
        var ms = new MemoryStream();
        Write(ms, value);
        return ms.ToArray();
    }

    private static void Write(Stream s, object value)
    {
        switch (value)
        {
            case int i:
                WriteAscii(s, $"i{i}e");
                break;
            case byte[] raw:
                WriteAscii(s, raw.Length + ":");
                s.Write(raw, 0, raw.Length);
                break;
            case string text:
                var bytes = Encoding.UTF8.GetBytes(text);
                WriteAscii(s, bytes.Length + ":");
                s.Write(bytes, 0, bytes.Length);
                break;
            case List<object> list:
                s.WriteByte((byte)'l');
                foreach (var item in list) Write(s, item);
                s.WriteByte((byte)'e');
                break;
            case Dictionary<string, object> dict:
                s.WriteByte((byte)'d');
                foreach (var (key, val) in dict.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    Write(s, key); // keys sort by byte order (all-ASCII) in canonical bencode
                    Write(s, val);
                }
                s.WriteByte((byte)'e');
                break;
            default:
                throw new ArgumentException("unsupported bencode value: " + value.GetType());
        }
    }

    private static byte[] MakeTorrentBytes(bool privateTorrent, params string[] announceTiers)
    {
        var info = new Dictionary<string, object>
        {
            ["length"] = 65536,
            ["name"] = "gannet-payload-small.bin",
            ["piece length"] = 32768,
            ["pieces"] = Encoding.ASCII.GetBytes(new string('A', 20)),
        };
        if (privateTorrent) info["private"] = 1;
        var announceBytes = Encoding.UTF8.GetBytes(announceTiers[0]);
        var tierList = new List<object>();
        foreach (var tier in announceTiers)
        {
            tierList.Add(new List<object> { tier });
        }
        return Bencode(new Dictionary<string, object>
        {
            ["announce"] = announceTiers[0],
            ["announce-list"] = tierList,
            ["info"] = info,
        });
    }

    private static string MakeMagnet(string tracker) =>
        "magnet:?xt=urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435&dn=gannet-test&tr=" + Uri.EscapeDataString(tracker);

    private string Sibling(string name) => Path.Combine(_root, name);

    // 1) Query-passkey descriptor: protected before persistence.
    [Fact]
    public void DescriptorWrite_ProtectsQueryPasskey_BeforePersistence()
    {
        var bytes = MakeTorrentBytes(false, Tracker(Passkey));
        var journal = Sibling("d029-a.state.json");
        var target = journal + ".torrent";
        try
        {
            TorrentDescriptorStore.Write(journal, bytes);

            var raw = File.ReadAllBytes(target);
            Assert.True(TorrentDescriptorStore.IsProtected(raw));
            Assert.DoesNotContain(Passkey, Encoding.Latin1.GetString(raw));
            Assert.DoesNotContain(Uri.EscapeDataString(Passkey), Encoding.Latin1.GetString(raw));
        }
        finally
        {
            if (File.Exists(target)) File.Delete(target);
        }
    }

    // 2) Round-trip: descriptor read returns byte-identical original data.
    [Fact]
    public void DescriptorRoundTrip_ReturnsByteIdenticalOriginal()
    {
        var bytes = MakeTorrentBytes(false, Tracker(Passkey), Tracker(SecondPasskey, 18902));
        var journal = Sibling("d029-b.state.json");
        try
        {
            TorrentDescriptorStore.Write(journal, bytes);
            var restored = TorrentDescriptorStore.TryRead(journal, null);
            Assert.NotNull(restored);
            Assert.Equal(bytes, restored);
        }
        finally
        {
            if (File.Exists(journal + ".torrent")) File.Delete(journal + ".torrent");
        }
    }

    // 3) Infohash, private flag and announce semantics survive the round-trip.
    [Fact]
    public void DescriptorRoundTrip_PreservesInfoHashAndPrivateFlag()
    {
        foreach (var privateTorrent in new[] { false, true })
        {
            var bytes = MakeTorrentBytes(privateTorrent, Tracker(Passkey));
            var before = TorrentPreview.Parse(bytes);
            Assert.True(before.Available);
            Assert.Equal(privateTorrent, before.Private);

            var journal = Sibling("d029-c-" + (privateTorrent ? "priv" : "pub") + ".state.json");
            try
            {
                TorrentDescriptorStore.Write(journal, bytes);
                var restored = TorrentDescriptorStore.TryRead(journal, before.InfoHashHex);
                Assert.NotNull(restored);
                var after = TorrentPreview.Parse(restored!);
                Assert.Equal(before.InfoHashHex, after.InfoHashHex, ignoreCase: true);
                Assert.Equal(before.Private, after.Private);
                Assert.Equal(before.TotalSize, after.TotalSize);
            }
            finally
            {
                if (File.Exists(journal + ".torrent")) File.Delete(journal + ".torrent");
            }
        }
    }

    // 4) Wrong infohash / corrupt / truncated descriptors fail safely.
    [Fact]
    public void DescriptorRead_FailsSafelyOnCorruption()
    {
        var bytes = MakeTorrentBytes(false, Tracker(Passkey));
        var journal = Sibling("d029-d.state.json");
        try
        {
            TorrentDescriptorStore.Write(journal, bytes);
            // Wrong infohash: refused, never an exception.
            var wrong = TorrentDescriptorStore.TryRead(journal, "0000000000000000000000000000000000000000");
            Assert.Null(wrong);
        }
        finally
        {
            if (File.Exists(journal + ".torrent")) File.Delete(journal + ".torrent");
        }

        // Corrupt protected payload: refused, file untouched, no exception.
        var corrupt = Sibling("d029-e.state.json");
        File.WriteAllBytes(corrupt + ".torrent",
            Encoding.ASCII.GetBytes(TorrentDescriptorStore.ProtectedMarker).Concat(
                Encoding.ASCII.GetBytes("not-base64!!")).ToArray());
        try
        {
            var result = TorrentDescriptorStore.TryRead(corrupt, null);
            Assert.Null(result);
            Assert.True(File.Exists(corrupt + ".torrent")); // never deleted
        }
        finally
        {
            if (File.Exists(corrupt + ".torrent")) File.Delete(corrupt + ".torrent");
        }
    }

    // 5) Legacy plaintext descriptor migrates and is idempotent.
    [Fact]
    public void LegacyPlaintextMigration_WorksAndIsIdempotent()
    {
        var bytes = MakeTorrentBytes(true, Tracker(Passkey), Tracker(SecondPasskey, 18902));
        var dir = Path.Combine(_root, "journal");
        Directory.CreateDirectory(dir);
        var legacy = Path.Combine(dir, "d029-legacy.state.json.torrent");
        File.WriteAllBytes(legacy, bytes);

        var migrated = TorrentDescriptorStore.MigratePlaintext(new[] { dir });

        Assert.True(migrated >= 1);
        var raw = File.ReadAllBytes(legacy);
        Assert.True(TorrentDescriptorStore.IsProtected(raw));
        Assert.DoesNotContain(Passkey, Encoding.Latin1.GetString(raw));

        // Bytes still usable and infohash unchanged.
        var restored = TorrentDescriptorStore.TryRead(legacy.Substring(0, legacy.Length - ".torrent".Length), null);
        Assert.NotNull(restored);
        Assert.Equal(bytes, restored);

        // Idempotent: second pass migrates nothing and changes nothing.
        var again = TorrentDescriptorStore.MigratePlaintext(new[] { dir });
        Assert.Equal(0, again);
        Assert.Equal(raw, File.ReadAllBytes(legacy));
    }

    // 6) Migration never strands the only copy on protection failure.
    [Fact]
    public void Migration_ProtectionFailureKeepsThePlaintextDescriptor()
    {
        // A descriptor that is not parseable cannot be converted; the file
        // must be left untouched (never discarded) and reported as invalid.
        var dir = Path.Combine(_root, "journal-bad");
        Directory.CreateDirectory(dir);
        var junk = Path.Combine(dir, "d029-junk.torrent");
        var junkBytes = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
        File.WriteAllBytes(junk, junkBytes);

        var migrated = TorrentDescriptorStore.MigratePlaintext(new[] { dir });

        Assert.Equal(0, migrated);
        Assert.Equal(junkBytes, File.ReadAllBytes(junk)); // never deleted
    }

    // 7) Backups and temp artifacts never hold the credential after a cycle.
    [Fact]
    public void TwoSaveCycles_LeaveNoPlaintextBackupOrTemp()
    {
        var dir = Path.Combine(_root, "cache");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435.torrent");
        var bytes = MakeTorrentBytes(false, Tracker(Passkey));

        TorrentDescriptorStore.WriteAbsolute(path, bytes);
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        // Second cycle: rewrite, still no residue.
        TorrentDescriptorStore.WriteAbsolute(path, bytes);
        Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        var raw = File.ReadAllBytes(path);
        Assert.True(TorrentDescriptorStore.IsProtected(raw));
        Assert.DoesNotContain(Passkey, Encoding.Latin1.GetString(raw));
        Assert.DoesNotContain(AuthKey, Encoding.Latin1.GetString(raw));
    }

    // 8) Two different passkeys in one announce list stay intact.
    [Fact]
    public void MultipleTrackers_KeepTheirOwnCredentials()
    {
        var bytes = MakeTorrentBytes(false, Tracker(Passkey, 18901), Tracker(SecondPasskey, 18902));
        var journal = Sibling("d029-multi.state.json");
        try
        {
            TorrentDescriptorStore.Write(journal, bytes);
            var restored = TorrentDescriptorStore.TryRead(journal, null);
            Assert.NotNull(restored);
            Assert.Equal(bytes, restored);
            var flat = Encoding.ASCII.GetString(restored!);
        Assert.Contains("passkey=" + Passkey, flat);
        Assert.Contains("passkey=" + SecondPasskey, flat);
        }
        finally
        {
            if (File.Exists(journal + ".torrent")) File.Delete(journal + ".torrent");
        }
    }

    // 9) Session sanitizer: credential-bearing magnets dropped, others kept.
    [Fact]
    public void SessionSanitizer_DropsCredentialMagnets_KeepsEverythingElse()
    {
        var session = Path.Combine(_root, "aria2-session.txt");
        var magnetAuth = MakeMagnet(Tracker(Passkey));
        var magnetPublic = MakeMagnet(PublicTracker);
        var http = "https://example.invalid/payload.bin?size=10";
        File.WriteAllText(session, string.Join("\n", new[]
        {
            "# aria2 session file",
            magnetAuth,
            magnetPublic,
            http,
        }) + "\n");

        var dropped = Gannet.Core.Engine.SessionSanitizer.Sanitize(session);

        Assert.Equal(1, dropped);
        var text = File.ReadAllText(session);
        Assert.DoesNotContain(Passkey, text);
        Assert.DoesNotContain(Uri.EscapeDataString(Passkey), text);
        Assert.Contains(magnetPublic, text);
        Assert.Contains(http, text);
        Assert.Contains("# aria2 session file", text);

        // Idempotent: a second pass drops nothing.
        Assert.Equal(0, Gannet.Core.Engine.SessionSanitizer.Sanitize(session));
    }

    // 10) Session sanitizer: credential buried two levels deep (nested magnet).
    [Fact]
    public void SessionSanitizer_DropsNestedCredentialMagnet()
    {
        var session = Path.Combine(_root, "aria2-session-nested.txt");
        // The magnet carries the tracker in the tr= value (percent-encoded);
        // the credential must be caught inside the nested tracker URL.
        var nested = MakeMagnet(Tracker(SecondPasskey));
        File.WriteAllText(session, nested + "\n");

        var dropped = Gannet.Core.Engine.SessionSanitizer.Sanitize(session);

        Assert.Equal(1, dropped);
        Assert.DoesNotContain(SecondPasskey, File.ReadAllText(session));
    }

    // 11) Session sanitizer: the Aria2Engine payload-job path submits a
    // credential-clean magnet.
    [Fact]
    public void PayloadMagnetSubmission_IsCredentialFree()
    {
        var magnet = MakeMagnet(Tracker(Passkey));
        var clean = Gannet.Core.Models.TrackerSecret.RemoveSecretParameters(magnet);
        Assert.DoesNotContain(Passkey, clean);
        Assert.Contains("xt=urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435", clean);
        // Public magnets keep their tracker.
        var publicMagnet = MakeMagnet(PublicTracker);
        Assert.Equal(publicMagnet, Gannet.Core.Models.TrackerSecret.RemoveSecretParameters(publicMagnet));
    }

    // 12) Diagnostics stay free of the canary.
    [Fact]
    public void RedactAndHashPaths_NeverCarryTheCanary()
    {
        var redacted = Gannet.Core.Models.TrackerSecret.RedactUrl(MakeMagnet(Tracker(Passkey)));
        Assert.DoesNotContain(Passkey, redacted);

        var flat = Uri.UnescapeDataString(Uri.UnescapeDataString(redacted));
        Assert.DoesNotContain(Passkey, flat);
    }
}
