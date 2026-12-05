namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Reads the existing Gannet logs without requiring the broken application to
/// expose a logger object. Only the tail is retained, and every line goes
/// through the crash redactor before it can reach a report.
/// </summary>
public static class CrashLogReader
{
    public const int DefaultMaxLines = 100;

    public static List<string> ReadRecent(string profileRoot, int maxLines = DefaultMaxLines)
    {
        var result = new Queue<string>(Math.Max(1, maxLines));
        if (string.IsNullOrWhiteSpace(profileRoot)) return result.ToList();

        foreach (var (label, path) in EnumerateLogs(profileRoot))
        {
            try
            {
                if (!File.Exists(path)) continue;
                foreach (var line in File.ReadLines(path))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    result.Enqueue($"[{label}] {CrashRedactor.Redact(line)}");
                    while (result.Count > maxLines) result.Dequeue();
                }
            }
            catch
            {
                // A locked or removed log is normal during a crash; do not let
                // log collection turn into a second failure.
            }
        }

        return result.ToList();
    }

    private static IEnumerable<(string Label, string Path)> EnumerateLogs(string root)
    {
        var logs = Path.Combine(root, "logs");
        for (var i = 9; i >= 1; i--)
            yield return ("gannet", Path.Combine(logs, $"gannet.log.{i}"));
        yield return ("gannet", Path.Combine(logs, "gannet.log"));
        yield return ("startup", Path.Combine(root, "startup.log"));
    }
}
