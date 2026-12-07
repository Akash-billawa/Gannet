using System.IO;
using System.Windows;

namespace Gannet.Shell;

internal static class ChangelogPrompt
{
    internal const string MarkerFileName = "changelog-seen.txt";

    internal static bool ShouldShow(string? currentVersion, string? lastSeenVersion)
    {
        if (string.IsNullOrWhiteSpace(currentVersion))
        {
            return false;
        }

        var current = currentVersion.Trim();
        var lastSeen = lastSeenVersion?.Trim();
        if (string.IsNullOrEmpty(lastSeen))
        {
            return true;
        }

        return !string.Equals(current, lastSeen, StringComparison.OrdinalIgnoreCase);
    }

    internal static string? ReadLastSeenVersion(string markerPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(markerPath) || !File.Exists(markerPath))
            {
                return null;
            }

            return File.ReadAllText(markerPath).Trim();
        }
        catch
        {
            return null;
        }
    }

    internal static void WriteLastSeenVersion(string markerPath, string version)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(markerPath))
            {
                return;
            }

            var directory = Path.GetDirectoryName(markerPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(markerPath, version.Trim());
        }
        catch
        {
            // Best-effort marker write; never fail startup.
        }
    }

    internal static bool TryShow(Window owner, string markerPath, string currentVersion)
    {
        var lastSeen = ReadLastSeenVersion(markerPath);
        if (!ShouldShow(currentVersion, lastSeen))
        {
            return false;
        }

        var (markdown, available) = ChangelogDigest.ReadBundled();
        if (!available)
        {
            return false;
        }

        try
        {
            if (ChangelogDigest.ExtractVersionSection(markdown, currentVersion) is null)
            {
                return false;
            }

            try
            {
                new ChangelogDigest(currentVersion) { Owner = owner }.ShowDialog();
            }
            catch
            {
                // Never let a dialog failure break startup.
            }

            return true;
        }
        finally
        {
            WriteLastSeenVersion(markerPath, currentVersion);
        }
    }
}
