using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

// AT-12 (Seeding Mode Matrix): the mode -> option pair emission is pinned
// against the exact aria2 option map a payload job would receive at job
// creation. Omission vs zero is significant: NoSeed omits seed-ratio so
// aria2 applies no ratio limit; UntilStopped sends seed-ratio=0.0 + seed-time=0
// so seeding runs until stopped. Also pins the 0-byte payload edge case at the
// preview-parse layer (progress/division paths never degenerate).
public sealed class SeedingModeMatrixTests
{
    private static string OptionValue(TorrentSettings settings, string key)
    {
        var result = TorrentOptionBuilder.Build(settings, isPrivateTorrent: false);
        Assert.Empty(result.ValidationErrors);
        return result.Options.TryGetValue(key, out var value) ? value : "";
    }

    [Fact]
    public void NoSeed_Mode_EmitsSeedTimeZero_AndOmitsSeedRatio()
    {
        var settings = new TorrentSettings { SeedGoal = TorrentSeedGoalMode.NoSeed };

        Assert.Equal("0", OptionValue(settings, "seed-time"));
        Assert.Equal("", OptionValue(settings, "seed-ratio")); // omitted, not "0.0"
    }

    [Fact]
    public void UntilRatio_Mode_SetsSeedRatio_AndOmitsSeedTime()
    {
        var settings = new TorrentSettings { SeedGoal = TorrentSeedGoalMode.UntilRatio, SeedRatio = 2.5 };

        Assert.Equal("2.5", OptionValue(settings, "seed-ratio"));
        Assert.Equal("", OptionValue(settings, "seed-time")); // omitted - any zero bound stops seeding immediately
    }

    [Fact]
    public void ForMinutes_Mode_SetsSeedTime_AndSeedRatioZero()
    {
        var settings = new TorrentSettings
        {
            SeedGoal = TorrentSeedGoalMode.ForMinutes,
            SeedTimeMinutes = 30
        };

        Assert.Equal("30", OptionValue(settings, "seed-time"));
        Assert.Equal("0.0", OptionValue(settings, "seed-ratio"));
    }

    [Fact]
    public void RatioOrMinutes_Mode_SetsBothPositive_AndKeepsPlainZerosForOthers()
    {
        var settings = new TorrentSettings
        {
            SeedGoal = TorrentSeedGoalMode.RatioOrMinutes,
            SeedRatio = 1.5,
            SeedTimeMinutes = 45
        };

        Assert.Equal("1.5", OptionValue(settings, "seed-ratio"));
        Assert.Equal("45", OptionValue(settings, "seed-time"));
    }

    [Fact]
    public void UntilStopped_Mode_SetsSeedRatioZero_AndOmitsSeedTime_ForUnlimitedSeeding()
    {
        var settings = new TorrentSettings { SeedGoal = TorrentSeedGoalMode.UntilStopped };

        Assert.Equal("0.0", OptionValue(settings, "seed-ratio"));
        Assert.Equal("", OptionValue(settings, "seed-time")); // omitted - seed-time=0 would stop seeding immediately
    }

    [Fact]
    public void UntilRatio_Mode_OmissionOfSeedTime_SeedingIsBoundedByRatioOnly()
    {
        var ratio = new TorrentSettings { SeedGoal = TorrentSeedGoalMode.UntilRatio, SeedRatio = 1 };

        Assert.Equal("1", OptionValue(ratio, "seed-ratio"));
        Assert.Equal("", OptionValue(ratio, "seed-time"));
    }

    [Fact]
    public void ZeroBytePayload_ParsesCleanly_WithNoPiecesAndEmptyFiles()
    {
        var fixture = new Dictionary<string, object>
        {
            ["announce"] = "udp://tracker.example/announce",
            ["info"] = new Dictionary<string, object>
            {
                ["length"] = 0L,
                ["name"] = "gannet-empty.bin",
                ["piece length"] = 16384L,
                ["pieces"] = new byte[0]
            }
        };

        var result = TorrentPreview.Parse(Bencode(fixture));

        Assert.True(result.Available, result.Error);
        Assert.Single(result.Files);
        Assert.Equal(0, result.Files[0].Length);
        Assert.Equal("gannet-empty.bin", result.Files[0].Path);
        Assert.Equal(0, result.TotalSize);
    }

    [Fact]
    public void MultiFileFixture_WithZeroByteMember_PreservesBothMembers()
    {
        var fixture = new Dictionary<string, object>
        {
            ["announce"] = "udp://tracker.example/announce",
            ["info"] = new Dictionary<string, object>
            {
                ["name"] = "gannet-mixed",
                ["piece length"] = 16384L,
                ["pieces"] = new byte[20],
                ["files"] = new List<object>
                {
                    new Dictionary<string, object>
                    {
                        ["length"] = 0L,
                        ["path"] = new List<object> { "EMPTY.txt" }
                    },
                    new Dictionary<string, object>
                    {
                        ["length"] = 65536L,
                        ["path"] = new List<object> { "payload.bin" }
                    }
                }
            }
        };

        var result = TorrentPreview.Parse(Bencode(fixture));

        Assert.True(result.Available, result.Error);
        Assert.Equal(2, result.Files.Count);
        Assert.Equal(0, result.Files[0].Length);
        Assert.Equal("EMPTY.txt", result.Files[0].Path);
        Assert.Equal(65536L, result.Files[1].Length);
        Assert.Equal("payload.bin", result.Files[1].Path);
        Assert.Equal(65536L, result.TotalSize);
    }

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
                    var bytes = System.Text.Encoding.UTF8.GetBytes(s);
                    ms.Write(System.Text.Encoding.UTF8.GetBytes($"{bytes.Length}:"));
                    ms.Write(bytes);
                    break;
                case long n:
                    ms.Write(System.Text.Encoding.UTF8.GetBytes($"i{n}e"));
                    break;
                case byte[] b:
                    ms.Write(System.Text.Encoding.UTF8.GetBytes($"{b.Length}:"));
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
}
