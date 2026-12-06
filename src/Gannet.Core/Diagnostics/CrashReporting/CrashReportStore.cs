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
    public const string PendingMarkerFileName = "pending";
    public const string PresentedMarkerFileName = "presented";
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
        var stamp = (report?.CreatedUtc ?? DateTimeOffset.UtcNow).UtcDateTime.ToString("yyyyMMdd-HHmmss");
        var rawId = string.IsNullOrWhiteSpace(report?.ReportId)
            ? ""
            : new string(report.ReportId.Where(char.IsLetterOrDigit).ToArray());
        var idPart = rawId.Length > 0
            ? rawId[..Math.Min(8, rawId.Length)]
            : Guid.NewGuid().ToString("N")[..8];
        var name = $"{stamp}-{idPart}";
        var path = Path.Combine(Root, name);
        var suffix = 1;
        while (Directory.Exists(path))
            path = Path.Combine(Root, $"{name}-{suffix++}");
        Directory.CreateDirectory(path);
        return path;
    }

    public (string MarkdownPath, string JsonPath) Save(CrashReport report, string? markdown = null, bool markPending = true)
    {
        var directory = CreateDirectory(report);
        var markdownPath = Path.Combine(directory, "report.md");
        var jsonPath = Path.Combine(directory, "report.json");
        File.WriteAllText(markdownPath, markdown ?? CrashMarkdown.Render(report));
        File.WriteAllText(jsonPath, JsonSerializer.Serialize(report, CrashReportJson.Options));
        if (markPending) WritePendingMarker(directory);
        Prune();
        return (markdownPath, jsonPath);
    }

    public void SaveInExistingDirectory(CrashReport report, string directory, bool markPending = true)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "report.md"), CrashMarkdown.Render(report));
        File.WriteAllText(Path.Combine(directory, "report.json"),
            JsonSerializer.Serialize(report, CrashReportJson.Options));
        if (markPending) WritePendingMarker(directory);
        Prune();
    }

    public void MarkPresented(string directory)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(directory)) return;
            var pendingPath = Path.Combine(directory, PendingMarkerFileName);
            if (File.Exists(pendingPath)) File.Delete(pendingPath);
            if (Directory.Exists(directory))
                File.WriteAllText(Path.Combine(directory, PresentedMarkerFileName), DateTimeOffset.UtcNow.ToString("O"));
        }
        catch
        {
        }
    }

    public bool IsPending(string directory)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(directory)) return false;
            return File.Exists(Path.Combine(directory, PendingMarkerFileName)) &&
                   !File.Exists(Path.Combine(directory, PresentedMarkerFileName));
        }
        catch
        {
            return false;
        }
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

    public string? FindLatestPendingReportJson()
    {
        foreach (var directory in EnumerateReportDirectories())
        {
            if (!IsPending(directory)) continue;
            var path = Path.Combine(directory, "report.json");
            if (File.Exists(path)) return path;
        }
        return null;
    }

    private static void WritePendingMarker(string directory)
    {
        try
        {
            File.WriteAllText(Path.Combine(directory, PendingMarkerFileName), DateTimeOffset.UtcNow.ToString("O"));
        }
        catch
        {
        }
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
