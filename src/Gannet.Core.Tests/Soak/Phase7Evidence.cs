using System.Text.Json;

namespace Gannet.Core.Tests.Soak;

/// <summary>
/// WP-M7: machine-generated evidence report for the live qualification soak.
/// Sections are merged under a process-wide lock so WP-7.1 and WP-7.2 can each
/// append atomically when both FinalSoak tests run in one dotnet test process.
/// </summary>
public static class Phase7Evidence
{
    private static readonly object Gate = new();

    public static string ReportPath =>
        Environment.GetEnvironmentVariable("GANNET_SOAK_REPORT_PATH")
        ?? Path.Combine("docs", "artifacts", "phase7-qualification-soak-report.json");

    public static int SoakMinutes()
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("GANNET_SOAK_MINUTES"), out var minutes)) return minutes;
        if (double.TryParse(Environment.GetEnvironmentVariable("GANNET_SOAK_HOURS"), out var hours))
            return (int)Math.Round(hours * 60);
        return 720; // 12 h default for the unattended launcher
    }

    public static int KillIterations()
        => int.TryParse(Environment.GetEnvironmentVariable("GANNET_CHAOS_KILLS"), out var k) ? k : 100;

    public static int FuzzIterations()
        => int.TryParse(Environment.GetEnvironmentVariable("GANNET_FUZZ_ITERATIONS"), out var n) ? n : 2500;

    public static void WriteSection(string section, object payload)
    {
        lock (Gate)
        {
            var path = ReportPath;
            var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(dir);
            var root = new Dictionary<string, object>();
            if (File.Exists(path))
            {
                try
                {
                    var existing = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                        File.ReadAllText(path));
                    if (existing is not null)
                        foreach (var pair in existing) root[pair.Key] = pair.Value;
                }
                catch { /* start a fresh report if the prior file is unreadable */ }
            }
            root[section] = payload;
            root["generatedUtc"] = DateTimeOffset.UtcNow.ToString("o");
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(root, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, overwrite: true);
        }
    }
}
