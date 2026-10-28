using System.IO;
using System.Text.Json;
using ReaDM.Core.Grabber;

namespace ReaDM.Shell;

/// <summary>
/// Persists Site Grabber projects. Definitions live in settings.json with the
/// rest of the user configuration; crawl results are separate per-project
/// files under %LOCALAPPDATA%\ReaDM\grabber so a large result set never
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
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ReaDM", "grabber");

    public static string ResultPath(string id) => Path.Combine(Root, id + ".json");

    public static string SyncPath(string id) => Path.Combine(Root, id + ".sync.json");

    public static GrabberSyncManifest LoadSync(string id)
    {
        try
        {
            var path = SyncPath(id);
            if (!File.Exists(path)) return new GrabberSyncManifest();
            return JsonSerializer.Deserialize<GrabberSyncManifest>(
                File.ReadAllText(path), JsonOptions) ?? new GrabberSyncManifest();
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
        File.WriteAllText(temp, JsonSerializer.Serialize(manifest, JsonOptions));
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
            return JsonSerializer.Deserialize<GrabberCrawlResult>(
                File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveResult(string id, GrabberCrawlResult result)
    {
        Directory.CreateDirectory(Root);
        var path = ResultPath(id);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(result, JsonOptions));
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
