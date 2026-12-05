using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

// TASK 0.60 (Feature F19 / C4, spec - "Seed-Existing-Files Flow"): unit
// pins for the seed-existing adoption path (preflight + option enforcement).
public sealed class TorrentSeedExistingFilesTests
{
    [Fact]
    public void SingleFileFound_TargetsTheExistingFileInPlace()
    {
        var dir = NewTempDirectory();
        try
        {
            var payload = Path.Combine(dir, "gannet-payload-large.bin");
            File.WriteAllBytes(payload, new byte[614400]);
            var preview = TorrentPreview.Parse(SingleFileTorrent(33, "gannet-payload-large.bin"));

            var result = TorrentSeedExistingService.ValidateExistingPayload(preview, dir);

            Assert.True(result.IsValid, result.ErrorMessage);
            Assert.Equal(1, result.MatchedFileCount);
            Assert.Equal(1, result.TotalFileCount);
            Assert.Equal(614400, result.MatchedBytes);
            Assert.Equal(payload, result.TargetPath);
            Assert.Equal(Path.GetFullPath(dir), result.ResolvedDirectory);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void SingleFileMissing_RefusalCarriesSpecMessage()
    {
        var dir = NewTempDirectory();
        try
        {
            var preview = TorrentPreview.Parse(SingleFileTorrent(33, "gannet-payload-large.bin"));
            var result = TorrentSeedExistingService.ValidateExistingPayload(preview, dir);

            Assert.False(result.IsValid);
            Assert.Contains("No matching payload files found in", result.ErrorMessage, StringComparison.Ordinal);
            Assert.Contains(dir, result.ErrorMessage, StringComparison.Ordinal);
            Assert.Null(result.TargetPath);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void MultiFile_FoundUnderRootFolder_IsValid()
    {
        var dir = NewTempDirectory();
        try
        {
            var root = Path.Combine(dir, "gannet-test-multi");
            Directory.CreateDirectory(root);
            File.WriteAllBytes(Path.Combine(root, "gannet-payload-large.bin"), new byte[614400]);
            File.WriteAllBytes(Path.Combine(root, "notes.txt"), Encoding.UTF8.GetBytes("fixture"));
            var preview = TorrentPreview.Parse(MultiFileTorrent("gannet-test-multi"));

            var result = TorrentSeedExistingService.ValidateExistingPayload(preview, dir);

            Assert.True(result.IsValid, result.ErrorMessage);
            Assert.Equal(preview.Files.Count, result.TotalFileCount);
            Assert.True(result.MatchedFileCount >= 1);
            Assert.Equal(Path.Combine(Path.GetFullPath(dir), "gannet-test-multi"), result.TargetPath);
            Assert.Equal(Path.GetFullPath(dir), result.ResolvedDirectory);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void MultiFile_FoundDirectlyInsideRootFolder_IsValid()
    {
        var dir = NewTempDirectory();
        try
        {
            // Operator pointed DIRECTLY at the torrent's root folder: the
            // payload files live directly inside it.
            var root = Path.Combine(dir, "gannet-test-multi");
            Directory.CreateDirectory(root);
            File.WriteAllBytes(Path.Combine(root, "gannet-payload-large.bin"), new byte[614400]);
            File.WriteAllBytes(Path.Combine(root, "notes.txt"), Encoding.UTF8.GetBytes("fixture"));
            var preview = TorrentPreview.Parse(MultiFileTorrent("gannet-test-multi"));

            var result = TorrentSeedExistingService.ValidateExistingPayload(preview, root);

            Assert.True(result.IsValid, result.ErrorMessage);
            // The chosen directory IS the root folder: its parent is the aria2 dir.
            Assert.Equal(Path.GetFullPath(dir), result.ResolvedDirectory);
            Assert.Equal(Path.GetFullPath(root), result.TargetPath);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void MultiFile_Missing_RefusalCarriesExpectedRoot()
    {
        var dir = NewTempDirectory();
        try
        {
            var preview = TorrentPreview.Parse(MultiFileTorrent("gannet-test-multi"));
            var result = TorrentSeedExistingService.ValidateExistingPayload(preview, dir);

            Assert.False(result.IsValid);
            Assert.Contains("No matching payload files found in", result.ErrorMessage, StringComparison.Ordinal);
            Assert.Contains("gannet-test-multi", result.ErrorMessage, StringComparison.Ordinal);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void PartialSelection_IsValidWithSelectedSubset()
    {
        var dir = NewTempDirectory();
        try
        {
            var root = Path.Combine(dir, "gannet-test-multi");
            Directory.CreateDirectory(root);
            File.WriteAllBytes(Path.Combine(root, "gannet-payload-large.bin"), new byte[614400]);
            var preview = TorrentPreview.Parse(MultiFileTorrent("gannet-test-multi"));
            var indices = preview.Files.Where(f => f.Path.EndsWith("gannet-payload-large.bin", StringComparison.Ordinal))
                .Select(f => f.Index).ToList();

            var result = TorrentSeedExistingService.ValidateExistingPayload(preview, dir, indices);

            Assert.True(result.IsValid, result.ErrorMessage);
            Assert.Equal(1, result.MatchedFileCount);
            Assert.Equal(1, result.TotalFileCount);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void ZeroLengthMember_IsMatchedByZeroLengthFile()
    {
        var dir = NewTempDirectory();
        try
        {
            File.WriteAllBytes(Path.Combine(dir, "empty.bin"), Array.Empty<byte>());
            var preview = TorrentPreview.Parse(SingleFileTorrent(0, "empty.bin"));

            var result = TorrentSeedExistingService.ValidateExistingPayload(preview, dir);

            Assert.True(result.IsValid, result.ErrorMessage);
            Assert.Equal(0, result.MatchedBytes);
        }
        finally
        {
            DeleteDirectory(dir);
        }
    }

    [Fact]
    public void UnsafeOrMissingDirectory_IsRefusedWithoutTouchingTheDisk()
    {
        var preview = TorrentPreview.Parse(SingleFileTorrent(33, "payload.bin"));

        // Relative path - refused, never resolved.
        var relative = TorrentSeedExistingService.ValidateExistingPayload(preview, "payloads");
        Assert.False(relative.IsValid);
        Assert.Contains("No matching payload files found in", relative.ErrorMessage, StringComparison.Ordinal);

        // Absolute but non-existent directory - refused.
        var missing = TorrentSeedExistingService.ValidateExistingPayload(
            preview, Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")));
        Assert.False(missing.IsValid);
        Assert.Contains("No matching payload files found in", missing.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void SeedExistingOptions_ForceCheckIntegrity_AndNeverBtSeedUnverified()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["check-integrity"] = "false",
            ["bt-seed-unverified"] = "true",
            ["seed-time"] = "0",
            ["seed-ratio"] = "0.0",
        };

        TorrentSeedExistingService.BuildSeedExistingOptions(map, TorrentSeedGoalMode.UntilRatio, null);

        Assert.Equal("true", map["check-integrity"]);
        Assert.False(map.ContainsKey("bt-seed-unverified"));
        // Non-NoSeed global goal keeps the existing seeding configuration.
        Assert.Equal("0", map["seed-time"]);
    }

    [Fact]
    public void SeedExistingOptions_NoSeedGlobalGoal_PromotesToUntilStopped()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["seed-time"] = "0",
        };

        TorrentSeedExistingService.BuildSeedExistingOptions(map, TorrentSeedGoalMode.NoSeed, null);

        Assert.Equal("true", map["check-integrity"]);
        Assert.False(map.ContainsKey("bt-seed-unverified"));
        Assert.False(map.ContainsKey("seed-time"));
        Assert.Equal("0.0", map["seed-ratio"]);
    }

    [Fact]
    public void SeedExistingOptions_ExplicitPerRowOverride_IsRespected()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["seed-time"] = "5",
        };

        // Per-row NoSeed override: the operator's explicit choice wins even
        // though the global goal is also NoSeed.
        var overrides = new TorrentPerTorrentOverrides { SeedGoal = TorrentSeedGoalMode.NoSeed };
        TorrentSeedExistingService.BuildSeedExistingOptions(map, TorrentSeedGoalMode.NoSeed, overrides);

        Assert.True(map.ContainsKey("seed-time"));
        Assert.Equal("5", map["seed-time"]);
        Assert.Equal("true", map["check-integrity"]);
    }

    [Fact]
    public void TorrentOptionBuilder_SeedExistingJob_NeverEmitsBtSeedUnverified()
    {
        var settings = new TorrentSettings
        {
            ReverifyExistingData = TorrentVerificationMode.Off,
            SeedGoal = TorrentSeedGoalMode.NoSeed,
            SeedTimeMinutes = 0,
        };

        var built = TorrentOptionBuilder.Build(settings, isPrivateTorrent: false);
        var map = new Dictionary<string, string>(built.Options, StringComparer.Ordinal);
        TorrentSeedExistingService.BuildSeedExistingOptions(map, settings.SeedGoal, null);

        Assert.Equal("true", map["check-integrity"]);
        Assert.False(map.ContainsKey("bt-seed-unverified"));
        Assert.Equal("0.0", map["seed-ratio"]);
        Assert.False(map.ContainsKey("seed-time"));
    }

    // ---- fixture helpers ---------------------------------------------------

    private static string NewTempDirectory()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gannet-seeder-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void DeleteDirectory(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }

    private static byte[] SingleFileTorrent(long length, string name) => BDict(
        ("announce", Enc("http://tracker.example/announce")),
        ("info", BDict(
            ("length", Int(length)),
            ("name", Enc(name)),
            ("piece length", Int(16384)),
            ("pieces", Enc("01234567890123456789")))));

    private static byte[] MultiFileTorrent(string root) => BDict(
        ("announce", Enc("http://tracker.example/announce")),
        ("info", BDict(
            ("files", BList(
                BDict(
                    ("length", Int(614400)),
                    ("path", BList(Enc("gannet-payload-large.bin")))),
                BDict(
                    ("length", Int(41)),
                    ("path", BList(Enc("notes.txt")))))),
            ("name", Enc(root)),
            ("piece length", Int(16384)),
            ("pieces", Enc("01234567890123456789")))));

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

    private static byte[] BList(params byte[][] items)
    {
        var parts = new List<byte[]> { new byte[] { (byte)'l' } };
        parts.AddRange(items);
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
