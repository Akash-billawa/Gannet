using System.IO;

namespace Gannet.Shell;

// Gannet's own v1 category defaults — industry-standard extension facts, not
// copied from IDM. The pixel-perfect parity table is deferred to observation
// of the running reference (docs/01 §7); adjusting entries there is data, not
// code. User-defined entries (folder tree) layer over the built-ins.
public sealed record DownloadCategory(string Name, string SaveDirName, string[] Extensions)
{
    // Custom categories use rooted SaveDirName; built-ins are subfolders of
    // the default download directory. Empty = default directory itself.
    public string ResolveDir(string defaultRoot)
        => Path.IsPathRooted(SaveDirName) ? SaveDirName
        : string.IsNullOrEmpty(SaveDirName) ? defaultRoot
        : Path.Combine(defaultRoot, SaveDirName);
}

public static class CategoryTaxonomy
{
    public static readonly DownloadCategory General = new("General", "", []);

    private static readonly DownloadCategory[] Builtins =
    [
        new DownloadCategory("Documents", "Documents",
            ["doc", "pdf", "xls", "xlsx", "ppt", "pptx", "txt", "rtf", "odt", "csv", "epub", "srt", "vtt", "sub", "ass"]),
        new DownloadCategory("Music", "Music",
            ["mp3", "aac", "wma", "mid", "midi", "flac", "ogg", "wav", "m4a"]),
        new DownloadCategory("Video", "Video",
            ["mp4", "mkv", "ts", "avi", "wmv", "mov", "flv", "webm", "mpg", "mpeg", "m4v"]),
        new DownloadCategory("Programs", "Programs",
            ["exe", "msi", "zip", "cab", "apk", "dmg"]),
        new DownloadCategory("Compressed", "Compressed",
            ["rar", "7z", "gz", "tar", "bz2", "xz", "iso"]),
    ];

    private static readonly object _userGate = new();
    private static DownloadCategory[] _user = [];

    // Registered at settings load; detection consults user entries first,
    // then built-ins, then falls back to General.
    public static void SetUserCategories(IEnumerable<UserCategory>? list)
    {
        var entries = list ?? [];
        lock (_userGate)
        {
            _user = entries
                .Where(u => !string.IsNullOrWhiteSpace(u.Name))
                .Select(u => new DownloadCategory(
                    u.Name.Trim(),
                    string.IsNullOrWhiteSpace(u.SaveDir) ? "" : u.SaveDir.Trim(),
                    u.Extensions.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => e.Trim().TrimStart('.')).ToArray()))
                .ToArray();
        }
    }

    public static IReadOnlyList<DownloadCategory> All
    {
        get { lock (_userGate) return [.. Builtins, .. _user]; }
    }

    public static bool IsBuiltin(string name)
        => Builtins.Any(b => b.Name == name) || name == General.Name;

    public static DownloadCategory DetectCategory(string fileName)
    {
        foreach (var category in All)
        {
            foreach (var ext in category.Extensions)
            {
                if (fileName.EndsWith("." + ext, StringComparison.OrdinalIgnoreCase))
                {
                    return category;
                }
            }
        }
        return General;
    }
}
