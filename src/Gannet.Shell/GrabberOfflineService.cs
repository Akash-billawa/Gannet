using System.IO;
using Gannet.Core.Grabber;

namespace Gannet.Shell;

/// <summary>
/// Applies offline link rewriting to the pages of one Grabber project. Called
/// after a completion edge settles; only rows that are Completed and still on
/// disk take part. Local paths are made relative to the project's output root,
/// and pages outside that root (a rooted custom category, for example) are
/// skipped rather than linked across drives.
/// </summary>
internal static class GrabberOfflineService
{
    public static int RewriteProject(GrabberProject project, AppSettings settings,
        IEnumerable<DownloadRow> rows)
    {
        if (!project.ConvertLinksForOffline) return 0;

        var root = BaseRoot(project, settings);
        var completed = rows
            .Where(row => string.Equals(row.SourceProject, project.Id, StringComparison.OrdinalIgnoreCase)
                && row.State == DownloadState.Completed
                && !string.IsNullOrWhiteSpace(row.Url)
                && File.Exists(row.TargetPath))
            .ToList();
        if (completed.Count == 0) return 0;

        var targets = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in completed)
        {
            var relative = RelativeUnderRoot(root, row.TargetPath);
            if (relative is not null) targets[row.Url] = relative;
        }
        if (targets.Count == 0) return 0;

        var rewritten = 0;
        foreach (var row in completed)
        {
            if (!IsHtml(row.TargetPath)) continue;
            var relative = RelativeUnderRoot(root, row.TargetPath);
            if (relative is null) continue;
            if (!Uri.TryCreate(row.Url, UriKind.Absolute, out var pageUrl)) continue;
            try
            {
                var result = GrabberOfflineRewriter.RewriteFile(
                    row.TargetPath, pageUrl, relative, targets);
                if (result.Changed) rewritten++;
            }
            catch (IOException)
            {
                // A locked page is retried on the next completion edge.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        return rewritten;
    }

    private static string BaseRoot(GrabberProject project, AppSettings settings)
    {
        if (string.Equals(project.SaveMode, "folder", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(project.SaveDirectory))
        {
            return Path.GetFullPath(project.SaveDirectory);
        }

        if (string.Equals(project.SaveMode, "category", StringComparison.OrdinalIgnoreCase))
        {
            var category = CategoryTaxonomy.All.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, project.SaveCategory, StringComparison.OrdinalIgnoreCase))
                ?? CategoryTaxonomy.General;
            return Path.GetFullPath(category.ResolveDir(settings.DefaultDirectory));
        }

        // per-category: category folders are siblings under the default root.
        return Path.GetFullPath(settings.DefaultDirectory);
    }

    private static string? RelativeUnderRoot(string root, string targetPath)
    {
        try
        {
            var rootFull = Path.GetFullPath(root);
            if (!rootFull.EndsWith(Path.DirectorySeparatorChar))
                rootFull += Path.DirectorySeparatorChar;
            var targetFull = Path.GetFullPath(targetPath);
            if (!targetFull.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) return null;
            return Path.GetRelativePath(rootFull, targetFull);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsHtml(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".html", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".htm", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".xhtml", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".shtml", StringComparison.OrdinalIgnoreCase);
    }
}
