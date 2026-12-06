using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Gannet.Core.Scanner;

// TASK 0.90 (F24): pure, never-throwing resolver for Windows Defender's
// MpCmdRun.exe using injected filesystem probes.
public static class DefenderLocator
{
    public const string ExecutableName = "MpCmdRun.exe";

    public static string? ResolveDefault() => Resolve();

    public static string? Resolve(
        Func<string, bool>? fileExists = null,
        Func<string, IEnumerable<string>>? enumerateDirectories = null,
        string? programFiles = null,
        string? programData = null,
        string? pathEnv = null)
    {
        try
        {
            var exists = fileExists ?? SafeFileExists;
            var enumDirs = enumerateDirectories ?? SafeEnumerateDirectories;

            var pf = programFiles ?? GetFolderOrEnv("ProgramFiles", Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrWhiteSpace(pf))
            {
                var candidate = SafeCombine(pf, "Windows Defender", ExecutableName);
                if (candidate is not null && ProbeExists(exists, candidate))
                    return candidate;
            }

            var pd = programData ?? GetFolderOrEnv("ProgramData", Environment.SpecialFolder.CommonApplicationData);
            if (!string.IsNullOrWhiteSpace(pd))
            {
                var platformRoot = SafeCombine(pd, "Microsoft", "Windows Defender", "Platform");
                if (platformRoot is not null)
                {
                    var fromPlatform = ResolveFromPlatform(platformRoot, exists, enumDirs);
                    if (fromPlatform is not null)
                        return fromPlatform;
                }
            }

            var pathVar = pathEnv ?? SafeGetEnv("PATH");
            if (!string.IsNullOrWhiteSpace(pathVar))
            {
                foreach (var rawSegment in pathVar.Split(
                    Path.PathSeparator,
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var segment = rawSegment.Trim('"').Trim();
                    if (string.IsNullOrWhiteSpace(segment)) continue;
                    var candidate = SafeCombine(segment, ExecutableName);
                    if (candidate is not null && ProbeExists(exists, candidate))
                        return candidate;
                }
            }
        }
        catch
        {
            // Never throw from Defender resolution.
        }

        return null;
    }

    private static string? ResolveFromPlatform(
        string platformRoot,
        Func<string, bool> exists,
        Func<string, IEnumerable<string>> enumDirs)
    {
        IEnumerable<string>? dirs;
        try
        {
            dirs = enumDirs(platformRoot);
        }
        catch
        {
            return null;
        }

        if (dirs is null) return null;

        var candidates = new List<(string Dir, int[] Version)>();
        foreach (var dir in dirs)
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var trimmed = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var folderName = Path.GetFileName(trimmed);
            var parsed = TryParsePlatformVersion(folderName);
            if (parsed is not null)
                candidates.Add((dir, parsed));
        }

        candidates.Sort((a, b) =>
        {
            var cmp = CompareVersionsDescending(a.Version, b.Version);
            return cmp != 0 ? cmp : StringComparer.OrdinalIgnoreCase.Compare(b.Dir, a.Dir);
        });

        foreach (var (dir, _) in candidates)
        {
            var candidate = Path.IsPathRooted(dir)
                ? SafeCombine(dir, ExecutableName)
                : SafeCombine(platformRoot, dir, ExecutableName);
            if (candidate is not null && ProbeExists(exists, candidate))
                return candidate;
        }

        return null;
    }

    private static int[]? TryParsePlatformVersion(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var parts = name.Split(new[] { '.', '-' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var nums = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var n))
                return null;
            nums[i] = n;
        }
        return nums;
    }

    private static int CompareVersionsDescending(int[] a, int[] b)
    {
        var max = Math.Max(a.Length, b.Length);
        for (var i = 0; i < max; i++)
        {
            var va = i < a.Length ? a[i] : 0;
            var vb = i < b.Length ? b[i] : 0;
            var cmp = vb.CompareTo(va);
            if (cmp != 0) return cmp;
        }
        return 0;
    }

    private static bool ProbeExists(Func<string, bool> exists, string path)
    {
        try { return exists(path); }
        catch { return false; }
    }

    private static bool SafeFileExists(string path)
    {
        try { return File.Exists(path); }
        catch { return false; }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.EnumerateDirectories(path) : Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static string? SafeCombine(params string[] parts)
    {
        try { return Path.Combine(parts); }
        catch { return null; }
    }

    private static string? SafeGetEnv(string name)
    {
        try { return Environment.GetEnvironmentVariable(name); }
        catch { return null; }
    }

    private static string? GetFolderOrEnv(string envName, Environment.SpecialFolder folder)
    {
        var fromEnv = SafeGetEnv(envName);
        if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv;
        try
        {
            var fromFolder = Environment.GetFolderPath(folder);
            return string.IsNullOrWhiteSpace(fromFolder) ? null : fromFolder;
        }
        catch
        {
            return null;
        }
    }
}
