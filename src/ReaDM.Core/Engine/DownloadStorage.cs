namespace ReaDM.Core.Engine;

/// <summary>
/// Resolves the folder ReaDM uses for scratch storage it still owns: crash
/// journals for segmented downloads and the stable work directories for
/// HLS/DASH runs. Downloads already in flight keep the path recorded in their
/// rows, so changing the setting never moves a live or resumable download.
/// </summary>
public static class DownloadStorage
{
    /// <summary>The built-in location, %LOCALAPPDATA%\ReaDM.</summary>
    public static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ReaDM");

    /// <summary>
    /// Creates the configured absolute path when it is usable, otherwise falls
    /// back to <paramref name="defaultRoot"/> (the built-in root by default).
    /// A blank configuration means the default root, and an unusable configured
    /// path never fails a download: the default is used instead.
    /// </summary>
    public static string ResolveTempRoot(string? configured, string? defaultRoot = null)
    {
        var fallback = EffectiveDefaultRoot(defaultRoot);
        if (TryCreateConfigured(configured, out var created, out _, defaultRoot))
            return created;

        // The default root itself is created as a best effort. If it cannot be
        // made either, returning it preserves the previous failure shape (the
        // caller observes the underlying IO error) instead of inventing a new
        // unrelated location.
        EnsureDirectory(fallback);
        return fallback;
    }

    /// <summary>
    /// Validates and creates the configured folder without falling back.
    /// Blank configuration is valid and resolves to the default root. The
    /// out parameters are the full path on success and a short user-facing
    /// reason on failure.
    /// </summary>
    public static bool TryCreateConfigured(string? configured, out string resolved, out string? error,
        string? defaultRoot = null)
    {
        var fallback = EffectiveDefaultRoot(defaultRoot);
        var value = (configured ?? "").Trim();
        if (value.Length == 0)
        {
            resolved = EnsureDirectory(fallback);
            error = null;
            return true;
        }

        if (!Path.IsPathFullyQualified(value))
        {
            resolved = fallback;
            error = "The temporary folder must be an absolute path.";
            return false;
        }

        try
        {
            resolved = Path.GetFullPath(value);
            Directory.CreateDirectory(resolved);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            resolved = fallback;
            error = "The temporary folder could not be created or is not writable.";
            return false;
        }
    }

    /// <summary>
    /// Pure default-root calculation, separated so tests can point the fallback
    /// at a scratch directory without touching %LOCALAPPDATA%.
    /// </summary>
    public static string EffectiveDefaultRoot(string? defaultRoot)
    {
        if (string.IsNullOrWhiteSpace(defaultRoot)) return DefaultRoot;
        try
        {
            return Path.GetFullPath(defaultRoot.Trim());
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return DefaultRoot;
        }
    }

    private static string EnsureDirectory(string path)
    {
        try { Directory.CreateDirectory(path); } catch { /* callers surface the IO error */ }
        return path;
    }
}
