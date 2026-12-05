using System.Security;

namespace Gannet.Core.Persistence;

/// <summary>
/// REQ-SEC-009: canonical containment + reparse-point guard for every
/// persistence file operation. Fail-closed on traversal, UNC escape and any
/// symlink/junction in the path from the data root to the target file.
/// </summary>
public static class PersistencePathGuard
{
    public static string Resolve(string rootPath, string candidatePath)
    {
        var root = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var candidate = Path.GetFullPath(candidatePath);
        var prefix = root + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new SecurityException($"Persistence path escapes the data root: {candidatePath}");

        // Walk every existing segment from the root down to and including the
        // target itself; a reparse point anywhere in the chain is refused.
        var relative = candidate.Substring(prefix.Length);
        var segments = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        foreach (var segment in segments)
        {
            current = Path.Combine(current, segment);
            if (!File.Exists(current) && !Directory.Exists(current)) break;
            var attrs = File.GetAttributes(current);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Refusing persistence operation through symlink/junction.");
        }
        return candidate;
    }

    public static void EnsureDirectory(string rootPath, string directoryPath)
    {
        var resolved = Resolve(rootPath, directoryPath);
        Directory.CreateDirectory(resolved);
    }
}
