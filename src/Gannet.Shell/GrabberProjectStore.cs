using System.IO;
using System.Text.Json;
using Gannet.Core.Grabber;

namespace Gannet.Shell;

/// <summary>
/// Persists Site Grabber projects. Definitions live in settings.json with the
/// rest of the user configuration; crawl results are separate per-project
/// files under %LOCALAPPDATA%\Gannet\grabber so a large result set never
/// bloats settings and can be deleted independently.
/// </summary>
public static class GrabberProjectStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static string Root => Path.Combine(
        Gannet.Core.Engine.ProfileRoot.Root, "grabber");

    public static string ResultPath(string id) => Path.Combine(Root, id + ".json");

    public static string SyncPath(string id) => Path.Combine(Root, id + ".sync.json");

    public static GrabberSyncManifest LoadSync(string id)
    {
        try
        {
            var path = SyncPath(id);
            if (!File.Exists(path)) return new GrabberSyncManifest();
            var manifest = JsonSerializer.Deserialize<GrabberSyncManifest>(
                File.ReadAllText(path), JsonOptions) ?? new GrabberSyncManifest();
            // D-027: restore the runtime URLs of a protected sync manifest.
            if (manifest.Files is not null)
            {
                var restored = new Dictionary<string, GrabberFileStamp>(StringComparer.Ordinal);
                foreach (var (key, stamp) in manifest.Files)
                {
                    restored[Gannet.Core.Models.TrackerSecret.UnprotectUrl(key)] = stamp;
                }
                manifest.Files = restored;
            }
            return manifest;
        }
        catch
        {
            return new GrabberSyncManifest();
        }
    }

    public static void SaveSync(string id, GrabberSyncManifest manifest)
    {
        Directory.CreateDirectory(Root);
        var path = SyncPath(id);
        var temp = path + ".tmp";
        // D-027: tracker credentials in the crawl URLs are encrypted before the
        // manifest is written; the in-memory manifest keeps the clear values.
        var protectedManifest = new GrabberSyncManifest
        {
            Version = manifest.Version,
            Files = manifest.Files is null
                ? new Dictionary<string, GrabberFileStamp>()
                : manifest.Files.ToDictionary(
                    kv => Gannet.Core.Models.TrackerSecret.ProtectUrl(kv.Key),
                    kv => kv.Value,
                    StringComparer.Ordinal)
        };
        File.WriteAllText(temp, JsonSerializer.Serialize(protectedManifest, JsonOptions));
        try
        {
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }
    }

    public static void DeleteSync(string id)
    {
        try
        {
            var path = SyncPath(id);
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
        }
    }

    public static GrabberCrawlResult? LoadResult(string id)
    {
        try
        {
            var path = ResultPath(id);
            if (!File.Exists(path)) return null;
            var result = JsonSerializer.Deserialize<GrabberCrawlResult>(
                File.ReadAllText(path), JsonOptions);
            if (result is not null) RestoreRuntimeUrls(result);
            return result;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// D-027: restore the runtime (decrypted) URLs of a stored crawl result.
    /// </summary>
    private static void RestoreRuntimeUrls(GrabberCrawlResult result)
    {
        result.StartUrl = Gannet.Core.Models.TrackerSecret.UnprotectUrl(result.StartUrl);
        foreach (var page in result.Pages ?? new List<GrabberPage>())
        {
            page.Url = Gannet.Core.Models.TrackerSecret.UnprotectUrl(page.Url);
            page.ParentUrl = Gannet.Core.Models.TrackerSecret.UnprotectUrl(page.ParentUrl);
        }
        foreach (var file in result.Files ?? new List<GrabberFile>())
        {
            file.Url = Gannet.Core.Models.TrackerSecret.UnprotectUrl(file.Url);
            file.Referrer = Gannet.Core.Models.TrackerSecret.UnprotectUrl(file.Referrer);
        }
        foreach (var issue in result.Issues ?? new List<GrabberIssue>())
        {
            issue.Url = Gannet.Core.Models.TrackerSecret.UnprotectUrl(issue.Url);
        }
    }

    public static void SaveResult(string id, GrabberCrawlResult result)
    {
        Directory.CreateDirectory(Root);
        var path = ResultPath(id);
        var temp = path + ".tmp";
        // D-027: tracker credentials in the crawl URLs are encrypted before the
        // result is written; the in-memory result keeps the clear values.
        var protectedResult = new GrabberCrawlResult
        {
            StartUrl = Gannet.Core.Models.TrackerSecret.ProtectUrl(result.StartUrl),
            ListingMode = result.ListingMode,
            Truncated = result.Truncated,
            CrawledAt = result.CrawledAt,
            Pages = (result.Pages ?? new List<GrabberPage>()).Select(p => new GrabberPage
            {
                Url = Gannet.Core.Models.TrackerSecret.ProtectUrl(p.Url),
                ParentUrl = Gannet.Core.Models.TrackerSecret.ProtectUrl(p.ParentUrl),
                Title = p.Title,
                Depth = p.Depth,
                IsExternal = p.IsExternal,
                LinkCount = p.LinkCount,
                LocalPath = p.LocalPath
            }).ToList(),
            Files = (result.Files ?? new List<GrabberFile>()).Select(f => new GrabberFile
            {
                Url = Gannet.Core.Models.TrackerSecret.ProtectUrl(f.Url),
                FileName = f.FileName,
                Referrer = Gannet.Core.Models.TrackerSecret.ProtectUrl(f.Referrer),
                Description = f.Description,
                Size = f.Size,
                ContentType = f.ContentType,
                LastModified = f.LastModified,
                ETag = f.ETag,
                IsPage = f.IsPage,
                IsDuplicate = f.IsDuplicate,
                IsChecked = f.IsChecked,
                LocalPath = f.LocalPath
            }).ToList(),
            Issues = (result.Issues ?? new List<GrabberIssue>()).Select(i => new GrabberIssue
            {
                Url = Gannet.Core.Models.TrackerSecret.ProtectUrl(i.Url),
                Message = i.Message
            }).ToList()
        };
        File.WriteAllText(temp, JsonSerializer.Serialize(protectedResult, JsonOptions));
        try
        {
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch { }
            throw;
        }
    }

    public static void DeleteResult(string id)
    {
        try
        {
            var path = ResultPath(id);
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
        }
    }

    public static string SuggestName(string startUrl)
    {
        try
        {
            var uri = new Uri(GrabberCrawler.NormalizeStartUrl(startUrl));
            var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
                ? uri.Host[4..]
                : uri.Host;
            return host.Length > 0 ? host : "Grabber project";
        }
        catch
        {
            return "Grabber project";
        }
    }

    /// <summary>Returns a name that is unique among the saved projects.</summary>
    public static string UniqueName(IEnumerable<GrabberProject> projects, string wanted,
        string? exceptId = null)
    {
        var name = string.IsNullOrWhiteSpace(wanted) ? "Grabber project" : wanted.Trim();
        var names = projects
            .Where(project => !string.Equals(project.Id, exceptId, StringComparison.OrdinalIgnoreCase))
            .Select(project => project.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(name)) return name;

        for (var index = 2; index < 10_000; index++)
        {
            var candidate = $"{name} ({index})";
            if (!names.Contains(candidate)) return candidate;
        }
        return $"{name} ({Guid.NewGuid():N})";
    }
}
