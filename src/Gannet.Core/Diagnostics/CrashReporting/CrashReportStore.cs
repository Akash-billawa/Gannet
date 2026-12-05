using System.Text.Json;

namespace Gannet.Core.Diagnostics.CrashReporting;

public static class CrashReportJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };
}

/// <summary>
/// Owns the on-disk reports. The application and the separate report window use
/// the same folder; the window only reads, except when the user edits the
/// description or the dump opt-in.
/// </summary>
public sealed class CrashReportStore
{
    public const int DefaultKeepReports = 10;
    private readonly int _keep;

    public CrashReportStore(string root, int keep = DefaultKeepReports)
    {
        Root = Path.GetFullPath(root);
        _keep = Math.Clamp(keep, 1, 100);
    }

    public string Root { get; }

    public string CreateDirectory(CrashReport report)
    {
        Directory.CreateDirectory(Root);
        var stamp = report.CreatedUtc.UtcDateTime.ToString("yyyyMMdd-HHmmss");
        var name = $"{stamp}-{report.ReportId[..Math.Min(8, report.ReportId.Length)]}";
        var path = Path.Combine(Root, name);
        var suffix = 1;
        while (Directory.Exists(path))
            path = Path.Combine(Root, $"{name}-{suffix++}");
        Directory.CreateDirectory(path);
        return path;
    }

    public (string MarkdownPath, string JsonPath) Save(CrashReport report, string? markdown = null)
    {
        var directory = CreateDirectory(report);
        var markdownPath = Path.Combine(directory, "report.md");
        var jsonPath = Path.Combine(directory, "report.json");
        File.WriteAllText(markdownPath, markdown ?? CrashMarkdown.Render(report));
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, CrashReportJson.Options));
        Prune();
        return (markdownPath, jsonPath);
    }

    public void SaveInExistingDirectory(CrashReport report, string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "report.md"), CrashMarkdown.Render(report));
        File.WriteAllText(Path.Combine(directory, "report.json"),
            JsonSerializer.Serialize(report, CrashReportJson.Options));
        Prune();
    }

    public CrashReport? Load(string jsonPath)
    {
        try
        {
            if (!File.Exists(jsonPath)) return null;
            return JsonSerializer.Deserialize<CrashReport>(File.ReadAllText(jsonPath), CrashReportJson.Options);
        }
        catch
        {
            return null;
        }
    }

    public CrashReport? LoadFromDirectory(string directory) =>
        Load(Path.Combine(directory, "report.json"));

    public IReadOnlyList<string> EnumerateReportDirectories()
    {
        try
        {
            if (!Directory.Exists(Root)) return Array.Empty<string>();
            return Directory.EnumerateDirectories(Root)
                .Where(d => File.Exists(Path.Combine(d, "report.json")))
                .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public string? FindLatestReportJson()
    {
        foreach (var directory in EnumerateReportDirectories())
        {
            var path = Path.Combine(directory, "report.json");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    public void Prune()
    {
        try
        {
            var directories = EnumerateReportDirectories().ToArray();
            foreach (var directory in directories.Skip(_keep))
            {
                try { Directory.Delete(directory, recursive: true); }
                catch { }
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// Counts crash directories created in the last <paramref name="window"/>.
    /// Used by the helper to stop restarting after repeated startup crashes.
    /// </summary>
    public int CountReportsSince(DateTimeOffset since)
    {
        var count = 0;
        foreach (var directory in EnumerateReportDirectories())
        {
            try
            {
                if (Directory.GetCreationTimeUtc(directory) >= since.UtcDateTime) count++;
            }
            catch
            {
            }
        }
        return count;
    }
}
