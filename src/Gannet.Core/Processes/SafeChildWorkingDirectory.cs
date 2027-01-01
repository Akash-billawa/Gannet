using System.Diagnostics;

namespace Gannet.Core.Processes;

/// <summary>
/// Ensures child processes launched by Gannet never inherit a working directory
/// inside the Gannet install root. On Windows, a running child whose current
/// directory sits inside the install tree prevents the updater from renaming
/// the install folder during in-app upgrades.
/// </summary>
public static class SafeChildWorkingDirectory
{
    private const string InstallVersionFileName = "install-version.json";

    private static readonly HashSet<string> LayoutSubdirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "app",
        "host",
        "installer",
        "connector",
        "runtime"
    };

    private static readonly Lazy<string?> CachedInstallRoot =
        new(() => DetectInstallRoot(AppContext.BaseDirectory));

    /// <summary>
    /// Cached install root detected from <see cref="AppContext.BaseDirectory"/>,
    /// or <see langword="null"/> when running from a dev or test output folder.
    /// </summary>
    public static string? ProtectedInstallRoot => CachedInstallRoot.Value;

    /// <summary>
    /// Detects the protected install root directory for a given application base
    /// directory. Checks the directory and its parent for install-version.json;
    /// otherwise checks whether the base directory is one of the layout folders
    /// (app, host, installer, connector, runtime) under a parent containing both
    /// app and host directories.
    /// </summary>
    public static string? DetectInstallRoot(string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory) || !Path.IsPathFullyQualified(baseDirectory))
            return null;

        try
        {
            var normalizedBase = NormalizePath(baseDirectory);

            if (File.Exists(Path.Combine(normalizedBase, InstallVersionFileName)))
                return normalizedBase;

            var baseInfo = new DirectoryInfo(normalizedBase);
            var parent = baseInfo.Parent;
            if (parent is null)
                return null;

            var normalizedParent = NormalizePath(parent.FullName);

            if (File.Exists(Path.Combine(normalizedParent, InstallVersionFileName)))
                return normalizedParent;

            if (LayoutSubdirectories.Contains(baseInfo.Name)
                && Directory.Exists(Path.Combine(normalizedParent, "app"))
                && Directory.Exists(Path.Combine(normalizedParent, "host")))
            {
                return normalizedParent;
            }
        }
        catch
        {
            // Detection is best-effort; treat unreadable or invalid paths as unknown.
        }

        return null;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="path"/> is equal to or
    /// nested under the detected install root using case-insensitive,
    /// separator-boundary comparison.
    /// </summary>
    public static bool IsInsideProtectedRoot(string path)
        => IsInsideProtectedRoot(path, ProtectedInstallRoot);

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="path"/> is equal to or
    /// nested under <paramref name="protectedRoot"/> using case-insensitive,
    /// separator-boundary comparison.
    /// </summary>
    public static bool IsInsideProtectedRoot(string? path, string? protectedRoot)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(protectedRoot))
            return false;

        if (!Path.IsPathFullyQualified(path) || !Path.IsPathFullyQualified(protectedRoot))
            return false;

        string fullPath;
        string fullRoot;
        try
        {
            fullPath = NormalizePath(path);
            fullRoot = NormalizePath(protectedRoot);
        }
        catch
        {
            return false;
        }

        if (string.Equals(fullPath, fullRoot, StringComparison.OrdinalIgnoreCase))
            return true;

        var prefix = Path.EndsInDirectorySeparator(fullRoot)
            ? fullRoot
            : fullRoot + Path.DirectorySeparatorChar;

        return fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Resolves a safe working directory using the detected install root.
    /// Returns <paramref name="preferredDirectory"/> only when it is non-empty,
    /// fully qualified, exists, and is not inside the protected root; otherwise
    /// returns <see cref="Path.GetTempPath"/>.
    /// </summary>
    public static string Resolve(string? preferredDirectory)
        => Resolve(preferredDirectory, ProtectedInstallRoot);

    /// <summary>
    /// Resolves a safe working directory against an explicit protected root.
    /// Returns <paramref name="preferredDirectory"/> only when it is non-empty,
    /// fully qualified, exists, and is not inside <paramref name="protectedRoot"/>;
    /// otherwise returns <see cref="Path.GetTempPath"/>.
    /// </summary>
    public static string Resolve(string? preferredDirectory, string? protectedRoot)
    {
        if (string.IsNullOrWhiteSpace(preferredDirectory) || !Path.IsPathFullyQualified(preferredDirectory))
            return Path.GetTempPath();

        try
        {
            var fullPreferred = NormalizePath(preferredDirectory);
            if (!Directory.Exists(fullPreferred))
                return Path.GetTempPath();

            if (IsInsideProtectedRoot(fullPreferred, protectedRoot))
                return Path.GetTempPath();

            return preferredDirectory;
        }
        catch
        {
            return Path.GetTempPath();
        }
    }

    /// <summary>
    /// Sets <see cref="ProcessStartInfo.WorkingDirectory"/> to a safe directory
    /// resolved from <paramref name="preferredDirectory"/> and returns the same
    /// <see cref="ProcessStartInfo"/> instance without modifying other properties.
    /// </summary>
    public static ProcessStartInfo Apply(ProcessStartInfo startInfo, string? preferredDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(startInfo);
        startInfo.WorkingDirectory = Resolve(preferredDirectory);
        return startInfo;
    }

    /// <summary>
    /// Best-effort startup hardening: moves the process current directory to the
    /// temp folder if it is currently inside the detected install root.
    /// </summary>
    public static void EnsureCurrentDirectoryOutsideInstallRoot()
        => EnsureCurrentDirectoryOutsideInstallRoot(ProtectedInstallRoot);

    /// <summary>
    /// Best-effort startup hardening against an explicit protected root.
    /// </summary>
    public static void EnsureCurrentDirectoryOutsideInstallRoot(string? protectedRoot)
    {
        try
        {
            if (IsInsideProtectedRoot(Environment.CurrentDirectory, protectedRoot))
                Environment.CurrentDirectory = Path.GetTempPath();
        }
        catch
        {
            // Startup hardening is best-effort.
        }
    }

    private static string NormalizePath(string path)
        => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
