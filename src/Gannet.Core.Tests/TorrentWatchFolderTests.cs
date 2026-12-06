using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

// TASK 0.59 (Feature F18 / C3, spec pages 3, 4, 11, 17, 20 / AT-04, AT-06,
// AT-11): watch folder for .torrent files — Core scanner contract.
public sealed class TorrentWatchFolderTests
{
    [Fact]
    public void ValidTorrent_AutoIngests_RenamesToImported_AndIsIdempotent()
    {
        var dir = NewTempDirectory();
        try
        {
            var bytes = SingleFileTorrent();
            Write(Path.Combine(dir, "drop.torrent"), bytes);

            var audit = new List<string>();
            var ingested = new List<TorrentWatchIngestCandidate>();
            var results = TorrentWatchFolderScanner.ScanAndProcessDirectory(
                dir, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                candidate => { ingested.Add(candidate); return true; },
                audit.Add);

            var single = Assert.Single(results);
            Assert.Equal(WatchFolderFileStatus.Ingested, single.Status);
            Assert.Single(ingested);
            Assert.Equal("drop.torrent", ingested[0].FileName);
            Assert.True(ingested[0].Preview.Available);
            Assert.Equal(TorrentPreview.Parse(bytes).InfoHashHex, ingested[0].Preview.InfoHashHex);
            Assert.False(File.Exists(Path.Combine(dir, "drop.torrent")));
            Assert.True(File.Exists(Path.Combine(dir, "drop.torrent.imported")));
            Assert.Contains(audit, line => line.StartsWith("watch-folder-ingested: file=drop.torrent infohash=", StringComparison.Ordinal));

            // Second scan must never re-ingest the same content.
            var secondAudit = new List<string>();
            var secondIngest = new List<TorrentWatchIngestCandidate>();
            var second = TorrentWatchFolderScanner.ScanAndProcessDirectory(
                dir, new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                candidate => { secondIngest.Add(candidate); return true; },
                secondAudit.Add);

            Assert.Empty(second);
            Assert.Empty(secondIngest);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void DuplicateInfoHash_SkipsCallback_RenamesImported_AndAudits()
    {
        var dir = NewTempDirectory();
        try
        {
            var bytes = SingleFileTorrent();
            var infoHash = TorrentPreview.Parse(bytes).InfoHashHex!;
            Write(Path.Combine(dir, "drop-dup.torrent"), bytes);

            var audit = new List<string>();
            var calls = 0;
            var results = TorrentWatchFolderScanner.ScanAndProcessDirectory(
                dir, new HashSet<string>(new[] { infoHash.ToUpperInvariant() }, StringComparer.OrdinalIgnoreCase),
                _ => { calls++; return true; },
                audit.Add);

            var single = Assert.Single(results);
            Assert.Equal(WatchFolderFileStatus.DuplicateSkipped, single.Status);
            Assert.Equal(infoHash, single.InfoHash);
            Assert.Equal(0, calls);
            Assert.False(File.Exists(Path.Combine(dir, "drop-dup.torrent")));
            Assert.True(File.Exists(Path.Combine(dir, "drop-dup.torrent.imported")));
            Assert.Contains(audit, line => line.StartsWith("watch-folder-duplicate-skipped: file=drop-dup.torrent infohash=", StringComparison.Ordinal));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void CorruptedTorrent_QuarantinedToInvalid_AndRejected()
    {
        var dir = NewTempDirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "corrupt.torrent"), Encoding.ASCII.GetBytes("not-bencode"));

            var audit = new List<string>();
            var calls = 0;
            var results = TorrentWatchFolderScanner.ScanAndProcessDirectory(
                dir, new HashSet<string>(),
                _ => { calls++; return true; },
                audit.Add);

            var single = Assert.Single(results);
            Assert.Equal(WatchFolderFileStatus.Rejected, single.Status);
            Assert.NotNull(single.Reason);
            Assert.Equal(0, calls);
            Assert.False(File.Exists(Path.Combine(dir, "corrupt.torrent")));
            Assert.True(File.Exists(Path.Combine(dir, "corrupt.torrent.invalid")));
            Assert.Contains(audit, line => line.StartsWith("watch-folder-rejected: file=corrupt.torrent reason=", StringComparison.Ordinal));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void PureV2Torrent_QuarantinedInvalid_WithSpecMessage()
    {
        var dir = NewTempDirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "v2-only.torrent"), V2OnlyTorrent());

            var audit = new List<string>();
            var calls = 0;
            var results = TorrentWatchFolderScanner.ScanAndProcessDirectory(
                dir, new HashSet<string>(),
                _ => { calls++; return true; },
                audit.Add);

            var single = Assert.Single(results);
            Assert.Equal(WatchFolderFileStatus.Rejected, single.Status);
            Assert.Equal(0, calls);
            Assert.Contains("Not supported by the download engine", single.Reason, StringComparison.Ordinal);
            Assert.True(File.Exists(Path.Combine(dir, "v2-only.torrent.invalid")));
            Assert.Contains(audit, line => line.Contains("reason=", StringComparison.Ordinal) && line.Contains("Not supported by the download engine", StringComparison.Ordinal));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void LockedByWriter_IsSkipped_NotQuarantined_NotIngested()
    {
        var dir = NewTempDirectory();
        try
        {
            var path = Path.Combine(dir, "inflight.torrent");
            File.WriteAllBytes(path, SingleFileTorrent());
            using var writer = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

            var calls = 0;
            var results = TorrentWatchFolderScanner.ScanAndProcessDirectory(
                dir, new HashSet<string>(),
                _ => { calls++; return true; },
                null);

            Assert.Empty(results);
            Assert.Equal(0, calls);
            Assert.True(File.Exists(path));
            Assert.False(File.Exists(path + ".invalid"));
            Assert.False(File.Exists(path + ".imported"));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void NonTorrentFiles_AndSiblingMarkers_AreIgnored()
    {
        var dir = NewTempDirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "old.torrent.imported"), SingleFileTorrent());
            File.WriteAllBytes(Path.Combine(dir, "old.torrent.invalid"), SingleFileTorrent());
            File.WriteAllBytes(Path.Combine(dir, "partial.part"), SingleFileTorrent());
            File.WriteAllBytes(Path.Combine(dir, "control.aria2"), SingleFileTorrent());
            File.WriteAllBytes(Path.Combine(dir, "payload.bin"), SingleFileTorrent());
            File.WriteAllBytes(Path.Combine(dir, "notes.torrent.txt"), SingleFileTorrent());

            var results = TorrentWatchFolderScanner.ScanAndProcessDirectory(
                dir, new HashSet<string>(), _ => true, null);

            Assert.Empty(results);
            Assert.True(File.Exists(Path.Combine(dir, "old.torrent.imported")));
            Assert.True(File.Exists(Path.Combine(dir, "old.torrent.invalid")));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void RenameCollision_IsUniquified_NeverOverwrites()
    {
        var dir = NewTempDirectory();
        try
        {
            var bytes = SingleFileTorrent();
            File.WriteAllBytes(Path.Combine(dir, "drop.torrent.imported"), Encoding.ASCII.GetBytes("pre-existing"));
            File.WriteAllBytes(Path.Combine(dir, "drop.torrent"), bytes);

            var results = TorrentWatchFolderScanner.ScanAndProcessDirectory(
                dir, new HashSet<string>(), _ => true, null);

            Assert.Single(results);
            Assert.Equal(WatchFolderFileStatus.Ingested, results[0].Status);
            Assert.Equal("pre-existing", File.ReadAllText(Path.Combine(dir, "drop.torrent.imported")));
            Assert.True(File.Exists(Path.Combine(dir, "drop-2.torrent.imported")));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void MissingOrUnqualifiedFolder_ReturnsNoResults_AndDoesNotThrow()
    {
        Assert.Empty(TorrentWatchFolderScanner.ScanAndProcessDirectory(null, new HashSet<string>(), _ => true, null));
        Assert.Empty(TorrentWatchFolderScanner.ScanAndProcessDirectory(
            Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")),
            new HashSet<string>(), _ => true, null));
        Assert.Empty(TorrentWatchFolderScanner.ScanAndProcessDirectory(
            "watch-in", new HashSet<string>(), _ => true, null));
    }

    [Fact]
    public void DeclinedCandidate_LeavesSourceFile_AndDoesNotCrash()
    {
        var dir = NewTempDirectory();
        try
        {
            Write(Path.Combine(dir, "declined.torrent"), SingleFileTorrent());
            var results = TorrentWatchFolderScanner.ScanAndProcessDirectory(
                dir, new HashSet<string>(), _ => false, null);

            var single = Assert.Single(results);
            Assert.Equal(WatchFolderFileStatus.Rejected, single.Status);
            Assert.True(File.Exists(Path.Combine(dir, "declined.torrent")));
            Assert.False(File.Exists(Path.Combine(dir, "declined.torrent.imported")));
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void WatchFolderSettings_AreReamDmScope_AndResetToFactory()
    {
        var baseline = new TorrentSettings();
        var working = baseline.Clone();
        working.WatchFolderEnabled = true;
        working.WatchFolderPath = @"C:\watch-folder";

        // Gannet scope: no engine restart, no New-torrents reconnect bar.
        Assert.False(TorrentEngineRestartDetector.RequiresEngineRestart(baseline, working));
        Assert.False(TorrentNewTorrentsScopeDetector.HasNewTorrentsChanges(baseline, working));
        // Factory: off / unconfigured.
        Assert.False(baseline.WatchFolderEnabled);
        Assert.Equal("", baseline.WatchFolderPath);

        var individual = working.Clone();
        Assert.True(TorrentSettingsResets.TryResetSetting(individual, nameof(TorrentSettings.WatchFolderEnabled)));
        Assert.True(TorrentSettingsResets.TryResetSetting(individual, nameof(TorrentSettings.WatchFolderPath)));
        Assert.False(individual.WatchFolderEnabled);
        Assert.Equal("", individual.WatchFolderPath);

        var section = working.Clone();
        Assert.True(TorrentSettingsResets.TryResetSection(section, "advanced"));
        Assert.False(section.WatchFolderEnabled);
        Assert.Equal("", section.WatchFolderPath);
    }

    // ---- fixture helpers (bencode) ------------------------------------------

    private static string NewTempDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gannet-watchfolder-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDirectory(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }

    private static void Write(string path, byte[] bytes) => File.WriteAllBytes(path, bytes);

    private static byte[] SingleFileTorrent() => BDict(
        ("announce", Enc("http://tracker.example/announce")),
        ("info", BDict(
            ("length", Int(33)),
            ("name", Enc("payload.bin")),
            ("piece length", Int(16384)),
            ("pieces", Enc("01234567890123456789")))));

    private static byte[] V2OnlyTorrent() => BDict(
        ("announce", Enc("http://tracker.example/announce")),
        ("info", BDict(
            ("length", Int(12)),
            ("meta version", Int(2)),
            ("name", Enc("v2-payload.bin")),
            ("piece length", Int(16384)))));

    private static byte[] Enc(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        return Cat(Encoding.ASCII.GetBytes($"{bytes.Length}:"), bytes);
    }

    private static byte[] Int(long value) => Encoding.ASCII.GetBytes($"i{value}e");

    private static byte[] BDict(params (string Key, byte[] Value)[] entries)
    {
        var parts = new List<byte[]> { new byte[] { (byte)'d' } };
        foreach (var (key, value) in entries)
        {
            parts.Add(Enc(key));
            parts.Add(value);
        }

        parts.Add(new byte[] { (byte)'e' });
        return Cat(parts.ToArray());
    }

    private static byte[] Cat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }

        return result;
    }
}
