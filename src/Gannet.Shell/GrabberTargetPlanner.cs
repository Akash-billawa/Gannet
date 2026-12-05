using System.IO;
using Gannet.Core.Grabber;

namespace Gannet.Shell;

/// <summary>One resolved destination for a checked Grabber file.</summary>
public sealed record GrabberTargetPlan(string Directory, string FileName, bool AllowExisting)
{
    public string FullPath => Path.Combine(Directory, FileName);
}

/// <summary>
/// Maps checked Grabber files onto their destination folders. With relative
/// subfolders on, the crawler's site layout is preserved under the project
/// root; with it off, only the file name is kept. Collisions use the
/// documented <c>name_2.ext</c> rule, except in overwrite mode where the exact
/// path is kept so the fresh download replaces the old file.
/// </summary>
public sealed class GrabberTargetPlanner
{
    private readonly GrabberProject _project;
    private readonly AppSettings _settings;
    private readonly bool _overwrite;
    private readonly HashSet<string> _reserved = new(StringComparer.OrdinalIgnoreCase);

    public GrabberTargetPlanner(GrabberProject project, AppSettings settings,
        IEnumerable<string>? alreadyClaimed = null, bool? overwriteOverride = null)
    {
        _project = project;
        _settings = settings;
        _overwrite = overwriteOverride ?? project.OverwriteExisting;
        foreach (var path in alreadyClaimed ?? [])
        {
            if (!string.IsNullOrWhiteSpace(path)) _reserved.Add(Path.GetFullPath(path));
        }
    }

    /// <summary>False when folder mode has no destination folder.</summary>
    public bool CanPlace => !string.Equals(_project.SaveMode, "folder", StringComparison.OrdinalIgnoreCase)
        || !string.IsNullOrWhiteSpace(_project.SaveDirectory);

    public GrabberTargetPlan Plan(GrabberFile file)
    {
        var root = RootFor(file);
        var relativePath = RelativePathFor(file);

        string fullPath;
        try
        {
            fullPath = GrabberPaths.GetSafeFullPath(root, relativePath);
        }
        catch (ArgumentException)
        {
            // A hostile or malformed relative path falls back to the bare name
            // rather than escaping the project's output folder.
            relativePath = FlatName(file);
            fullPath = Path.Combine(Path.GetFullPath(root), relativePath);
        }

        var directory = Path.GetDirectoryName(fullPath) ?? Path.GetFullPath(root);
        var fileName = Path.GetFileName(fullPath);
        var allowExisting = _overwrite;

        if (!allowExisting)
        {
            fileName = GrabberPaths.MakeUniqueFileName(fileName,
                candidate => IsTaken(directory, candidate, checkDisk: true));
        }
        else
        {
            // Overwrite may replace files already on disk, but two checked
            // rows must never write into the same path within one batch.
            var exact = Path.Combine(directory, fileName);
            if (_reserved.Contains(exact))
            {
                fileName = GrabberPaths.MakeUniqueFileName(fileName,
                    candidate => IsTaken(directory, candidate, checkDisk: false));
            }
        }

        var plan = new GrabberTargetPlan(directory, fileName, allowExisting);
        _reserved.Add(Path.GetFullPath(plan.FullPath));
        return plan;
    }

    /// <summary>True when a previously recorded target still belongs to this
    /// project's output folder. A moved project must not overwrite a file that
    /// now lives outside the current root.</summary>
    public bool IsUnderRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            var root = RootForMode();
            var rootFull = Path.GetFullPath(root);
            if (!rootFull.EndsWith(Path.DirectorySeparatorChar))
                rootFull += Path.DirectorySeparatorChar;
            var targetFull = Path.GetFullPath(path);
            return targetFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private string RootForMode()
    {
        if (string.Equals(_project.SaveMode, "folder", StringComparison.OrdinalIgnoreCase))
        {
            return !string.IsNullOrWhiteSpace(_project.SaveDirectory)
                ? _project.SaveDirectory
                : _settings.DefaultDirectory;
        }
        if (string.Equals(_project.SaveMode, "category", StringComparison.OrdinalIgnoreCase))
        {
            return FindCategory(_project.SaveCategory).ResolveDir(_settings.DefaultDirectory);
        }
        return _settings.DefaultDirectory;
    }

    private string RootFor(GrabberFile file)
    {
        if (string.Equals(_project.SaveMode, "folder", StringComparison.OrdinalIgnoreCase))
        {
            return !string.IsNullOrWhiteSpace(_project.SaveDirectory)
                ? _project.SaveDirectory
                : _settings.DefaultDirectory;
        }

        if (string.Equals(_project.SaveMode, "category", StringComparison.OrdinalIgnoreCase))
        {
            return FindCategory(_project.SaveCategory).ResolveDir(_settings.DefaultDirectory);
        }

        // per-category: each file follows the extension routing the normal
        // DownloadManager uses, so the folder and the row's Category agree.
        return CategoryTaxonomy.DetectCategory(file.FileName)
            .ResolveDir(_settings.DefaultDirectory);
    }

    private string RelativePathFor(GrabberFile file)
    {
        if (_project.UseRelativeSubfolders)
        {
            var local = (file.LocalPath ?? "").Replace('\\', '/').Trim('/');
            if (local.Length > 0) return local;
            return GrabberPaths.BuildRelativePath(file.Url, useRelativeSubfolders: true,
                file.IsPage, fileNameOverride: NullIfEmpty(file.FileName));
        }

        return FlatName(file);
    }

    private static string FlatName(GrabberFile file)
    {
        var local = Path.GetFileName((file.LocalPath ?? "").Replace('/', Path.DirectorySeparatorChar));
        if (!string.IsNullOrWhiteSpace(local)) return GrabberPaths.SanitizeFileName(local);
        return GrabberPaths.BuildRelativePath(file.Url, useRelativeSubfolders: false,
            file.IsPage, fileNameOverride: NullIfEmpty(file.FileName));
    }

    private static string? NullIfEmpty(string value)
        => string.IsNullOrWhiteSpace(value) ? null : value;

    private static DownloadCategory FindCategory(string? name)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            var wanted = CategoryTaxonomy.All.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
            if (wanted is not null) return wanted;
        }
        return CategoryTaxonomy.General;
    }

    private bool IsTaken(string directory, string fileName, bool checkDisk)
    {
        var candidate = Path.GetFullPath(Path.Combine(directory, fileName));
        if (_reserved.Contains(candidate)) return true;
        if (!checkDisk) return false;
        return File.Exists(candidate) || Directory.Exists(candidate);
    }
}
