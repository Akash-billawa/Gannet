using System.Collections.Concurrent;
using System.IO;
using System.Text;

namespace Gannet.Core.Organization;

// Central, extensible, deterministic category mapping for download organization.
// Gannet classifies by what the resolved resource actually IS (its verified
// filename, its verified MIME type) - never by the landing page or the
// transfer protocol alone. A torrent of an ISO lands in Disk Images; a
// torrent of a .torrent descriptor lands in Torrents.
public static class DownloadOrganizer
{
    public const string Documents = "Documents";
    public const string Images = "Images";
    public const string Videos = "Videos";
    public const string Audio = "Audio";
    public const string Compressed = "Compressed";
    public const string Installers = "Installers";
    public const string DiskImages = "Disk Images";
    public const string Ebooks = "Ebooks";
    public const string CodeData = "Code & Data";
    public const string Fonts = "Fonts";
    public const string Torrents = "Torrents";
    public const string Other = "Other";

    public static readonly IReadOnlyList<string> Categories = Array.AsReadOnly(new[]
    {
        Documents, Images, Videos, Audio, Compressed, Installers,
        DiskImages, Ebooks, CodeData, Fonts, Torrents, Other
    });

    public static readonly IReadOnlyDictionary<string, string> DefaultFolderNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["General"] = "",
            [Documents] = "Documents",
            [Images] = "Images",
            [Videos] = "Videos",
            [Audio] = "Audio",
            [Compressed] = "Compressed",
            [Installers] = "Installers",
            [DiskImages] = "Disk Images",
            [Ebooks] = "Ebooks",
            [CodeData] = "Code & Data",
            [Fonts] = "Fonts",
            [Torrents] = "Torrents",
            [Other] = "Other",
        };

    private static readonly (string Suffix, string Category)[] CompoundMap =
    [
        (".tar.gz", Compressed),
        (".tar.bz2", Compressed),
        (".tar.xz", Compressed),
        (".tar.zst", Compressed),
        (".tgz", Compressed),
        (".tbz", Compressed),
        (".txz", Compressed),
        (".pkg", Installers),
        (".msi", Installers),
        (".msix", Installers),
        (".msixbundle", Installers),
        (".appx", Installers),
        (".appxbundle", Installers),
        (".ddeb", Installers),
        (".epub", Ebooks),
    ];

    private static readonly IReadOnlyDictionary<string, string> ExtensionMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Documents
            ["pdf"] = Documents, ["doc"] = Documents, ["docx"] = Documents, ["xls"] = Documents,
            ["xlsx"] = Documents, ["ppt"] = Documents, ["pptx"] = Documents, ["txt"] = Documents,
            ["rtf"] = Documents, ["odt"] = Documents, ["ods"] = Documents, ["odp"] = Documents,
            ["pages"] = Documents, ["numbers"] = Documents, ["key"] = Documents, ["wpd"] = Documents,
            ["srt"] = Documents, ["vtt"] = Documents, ["sub"] = Documents, ["ass"] = Documents,
            ["smi"] = Documents, ["djvu"] = Documents,
            // Images
            ["png"] = Images, ["jpg"] = Images, ["jpeg"] = Images, ["gif"] = Images, ["bmp"] = Images,
            ["tiff"] = Images, ["tif"] = Images, ["webp"] = Images, ["svg"] = Images, ["ico"] = Images,
            ["heic"] = Images, ["heif"] = Images, ["jxl"] = Images, ["avif"] = Images, ["psd"] = Images,
            ["raw"] = Images, ["cr2"] = Images, ["nef"] = Images,
            // Videos
            ["mp4"] = Videos, ["mkv"] = Videos, ["ts"] = Videos, ["avi"] = Videos, ["wmv"] = Videos,
            ["mov"] = Videos, ["flv"] = Videos, ["webm"] = Videos, ["mpg"] = Videos, ["mpeg"] = Videos,
            ["m4v"] = Videos, ["3gp"] = Videos, ["ogv"] = Videos, ["mts"] = Videos, ["m2ts"] = Videos,
            // Audio
            ["mp3"] = Audio, ["aac"] = Audio, ["wma"] = Audio, ["mid"] = Audio, ["midi"] = Audio,
            ["flac"] = Audio, ["ogg"] = Audio, ["wav"] = Audio, ["m4a"] = Audio, ["opus"] = Audio,
            ["aiff"] = Audio, ["aif"] = Audio, ["au"] = Audio, ["amr"] = Audio,
            // Compressed
            ["zip"] = Compressed, ["rar"] = Compressed, ["7z"] = Compressed, ["tar"] = Compressed,
            ["gz"] = Compressed, ["bz2"] = Compressed, ["xz"] = Compressed, ["zst"] = Compressed,
            ["cab"] = Compressed, ["lzh"] = Compressed, ["lzo"] = Compressed, ["arj"] = Compressed,
            ["ace"] = Compressed, ["zipx"] = Compressed,
            // Installers & programs
            ["exe"] = Installers, ["msi"] = Installers, ["msp"] = Installers, ["msix"] = Installers,
            ["msixbundle"] = Installers, ["appx"] = Installers, ["appxbundle"] = Installers,
            ["apk"] = Installers, ["apks"] = Installers, ["dmg"] = Installers, ["pkg"] = Installers,
            ["deb"] = Installers, ["rpm"] = Installers, ["appimage"] = Installers, ["run"] = Installers,
            ["jar"] = Installers, ["com"] = Installers, ["bat"] = Installers, ["cmd"] = Installers,
            ["ps1"] = Installers, ["sh"] = Installers,
            // Disk images
            ["iso"] = DiskImages, ["img"] = DiskImages, ["udf"] = DiskImages, ["daa"] = DiskImages,
            ["nrg"] = DiskImages, ["vhd"] = DiskImages, ["vhdx"] = DiskImages, ["vmdk"] = DiskImages,
            ["qcow2"] = DiskImages, ["fat"] = DiskImages, ["vhds"] = DiskImages,
            // Ebooks
            ["epub"] = Ebooks, ["mobi"] = Ebooks, ["azw"] = Ebooks, ["azw3"] = Ebooks, ["azw4"] = Ebooks,
            ["fb2"] = Ebooks, ["lit"] = Ebooks, ["cbz"] = Ebooks, ["cbr"] = Ebooks, ["prc"] = Ebooks,
            // Code & data
            ["py"] = CodeData, ["js"] = CodeData, ["mjs"] = CodeData, ["tsx"] = CodeData,
            ["jsx"] = CodeData, ["html"] = CodeData, ["htm"] = CodeData, ["css"] = CodeData, ["scss"] = CodeData,
            ["json"] = CodeData, ["jsonl"] = CodeData, ["ndjson"] = CodeData, ["xml"] = CodeData,
            ["yaml"] = CodeData, ["yml"] = CodeData, ["toml"] = CodeData, ["ini"] = CodeData, ["env"] = CodeData,
            ["csv"] = CodeData, ["tsv"] = CodeData, ["log"] = CodeData, ["sql"] = CodeData, ["db"] = CodeData,
            ["sqlite"] = CodeData, ["sqlite3"] = CodeData, ["parquet"] = CodeData, ["avro"] = CodeData,
            ["md"] = CodeData, ["markdown"] = CodeData, ["ipynb"] = CodeData, ["r"] = CodeData,
            ["c"] = CodeData, ["cc"] = CodeData, ["cpp"] = CodeData, ["cxx"] = CodeData, ["h"] = CodeData,
            ["hpp"] = CodeData, ["cs"] = CodeData, ["java"] = CodeData, ["go"] = CodeData, ["rs"] = CodeData,
            ["rb"] = CodeData, ["php"] = CodeData, ["swift"] = CodeData, ["kt"] = CodeData, ["kts"] = CodeData,
            ["dart"] = CodeData, ["scala"] = CodeData, ["lua"] = CodeData, ["pl"] = CodeData, ["pm"] = CodeData,
            ["asm"] = CodeData, ["s"] = CodeData, ["proto"] = CodeData, ["graphql"] = CodeData,
            ["thrift"] = CodeData, ["gradle"] = CodeData, ["cmake"] = CodeData, ["jinja"] = CodeData,
            ["awk"] = CodeData, ["tex"] = CodeData, ["bib"] = CodeData, ["rkt"] = CodeData, ["tcl"] = CodeData,
            // Fonts
            ["ttf"] = Fonts, ["otf"] = Fonts, ["woff"] = Fonts, ["woff2"] = Fonts, ["eot"] = Fonts,
            ["fnt"] = Fonts, ["fon"] = Fonts, ["pfb"] = Fonts, ["pfm"] = Fonts, ["bdf"] = Fonts,
            // Torrents
            ["torrent"] = Torrents, ["dms"] = Torrents, ["p7s"] = Torrents, ["signature"] = Torrents,
        };

    private static readonly IReadOnlyDictionary<string, string> MimeMap =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["application/pdf"] = Documents,
            ["application/zip"] = Compressed,
            ["application/x-7z-compressed"] = Compressed,
            ["application/x-rar-compressed"] = Compressed,
            ["application/vnd.rar"] = Compressed,
            ["application/x-freearc"] = Compressed,
            ["application/x-tar"] = Compressed,
            ["application/x-gzip"] = Compressed,
            ["application/gzip"] = Compressed,
            ["application/x-bzip2"] = Compressed,
            ["application/x-xz"] = Compressed,
            ["application/vnd.ms-cab-compressed"] = Compressed,
            ["application/x-iso9660-image"] = DiskImages,
            ["application/x-cd-image"] = DiskImages,
            ["application/epub+zip"] = Ebooks,
            ["application/x-msdownload"] = Installers,
            ["application/x-msdos-program"] = Installers,
            ["application/vnd.microsoft.portable-executable"] = Installers,
            ["application/x-msi"] = Installers,
            ["application/x-macbinary"] = Installers,
            ["application/font-sfnt"] = Fonts, ["font/ttf"] = Fonts, ["font/otf"] = Fonts,
            ["font/woff"] = Fonts, ["font/woff2"] = Fonts,
            ["application/x-bittorrent"] = Torrents,
            ["text/csv"] = CodeData,
            ["text/markdown"] = CodeData,
            ["application/json"] = CodeData,
            ["application/xml"] = CodeData,
            ["text/xml"] = CodeData,
            ["application/sql"] = CodeData,
            ["application/x-python-code"] = CodeData,
            ["text/x-python"] = CodeData,
            ["application/javascript"] = CodeData,
            ["text/javascript"] = CodeData,
            ["text/html"] = CodeData,
            ["text/css"] = CodeData,
            ["text/yaml"] = CodeData,
        };

    // Decide a file's category from what it is, NOT from how it was fetched.
    // Extension match is authoritative; MIME is consulted only when the name
    // yields nothing. Landing pages, referers and protocols never classify.
    public static string Categorize(string? fileName, string? contentType = null,
        bool isTorrentPayload = false, bool isTorrentDescriptor = false)
    {
        if (isTorrentDescriptor) return Torrents;
        var name = (fileName ?? "").Trim().TrimEnd('.');
        if (name.Length > 0)
        {
            var fromName = CategorizeByName(name);
            if (fromName is not null) return fromName;
        }
        var fromMime = CategorizeByMime(contentType);
        return fromMime ?? Other;
    }

    private static string? CategorizeByName(string name)
    {
        var lower = name.ToLowerInvariant();
        foreach (var (suffix, category) in CompoundMap)
        {
            if (lower.EndsWith(suffix, StringComparison.Ordinal)) return category;
        }
        var ext = Path.GetExtension(lower).TrimStart('.');
        if (ext.Length == 0) return null;
        return ExtensionMap.TryGetValue(ext, out var category2) ? category2 : null;
    }

    private static string? CategorizeByMime(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) return null;
        var mime = contentType.Split(';')[0].Trim().ToLowerInvariant();
        if (MimeMap.TryGetValue(mime, out var category)) return category;
        if (mime.StartsWith("image/", StringComparison.Ordinal)) return Images;
        if (mime.StartsWith("video/", StringComparison.Ordinal)) return Videos;
        if (mime.StartsWith("audio/", StringComparison.Ordinal)) return Audio;
        if (mime.StartsWith("font/", StringComparison.Ordinal)) return Fonts;
        if (mime is "text/plain" or "text/rtf" or "text/calendar" or "text/x-log") return Documents;
        return null;
    }

    public static string DefaultRoot()
    {
        if (Gannet.Core.Engine.ProfileRoot.TestModeEnabled && Gannet.Core.Engine.ProfileRoot.Root is { Length: > 0 } root)
            return Path.Combine(root, "downloads");
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(profile))
            return Path.Combine(profile, "Downloads");
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Downloads");
    }

    public static string FolderNameFor(string category, IReadOnlyDictionary<string, string>? folderNameOverrides)
    {
        if (folderNameOverrides is { Count: > 0 }
            && folderNameOverrides.TryGetValue(category, out var custom)
            && !string.IsNullOrWhiteSpace(custom))
        {
            var sanitized = SanitizeFolderName(custom, DefaultFolderNameFor(category));
            return sanitized.Length > 0 ? sanitized : DefaultFolderNameFor(category);
        }
        return DefaultFolderNameFor(category);
    }

    public static string DefaultFolderNameFor(string category)
    {
        if (string.Equals(category, "General", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(category))
            return "";
        return DefaultFolderNames.TryGetValue(category, out var name) ? name : DefaultFolderNames[Other];
    }

    // Folder name sanitization for a single segment: no separators, no drive,
    // no traversal, no reserved names, bounded length.
    public static string SanitizeFolderName(string name, string fallback)
    {
        var sanitized = SanitizeFileName(name ?? string.Empty, fallback);
        if (sanitized.Length == 0) sanitized = fallback;
        if (sanitized.Contains("..", StringComparison.Ordinal)) sanitized = fallback;
        if (sanitized.Length > 60) sanitized = sanitized[..60].TrimEnd(' ', '.');
        return sanitized.Length == 0 ? fallback : sanitized;
    }

    // The default root's one legal destination for `category`:
    // %root%\<folder-name>. The folder is created if missing (unless
    // createDirectory is false, for display-only resolution where creating
    // unused folders would pollute the user's disk). On any failure the
    // caller gets the plain root back plus an error message; adding a
    // download is never blocked by folder creation.
    public static string ResolveCategoryDirectory(string root, string category,
        IReadOnlyDictionary<string, string>? folderNameOverrides, out string? error,
        bool createDirectory = true)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(root)) root = DefaultRoot();
        var rootFull = Path.GetFullPath(root);
        var folder = FolderNameFor(category, folderNameOverrides);
        var dir = Path.GetFullPath(Path.Combine(rootFull, folder));
        if (!IsInsideRoot(rootFull, dir))
        {
            error = $"The folder name '{folder}' escapes the download root; falling back to '{DefaultFolderNames[Other]}'.";
            dir = Path.GetFullPath(Path.Combine(rootFull, DefaultFolderNames[Other]));
        }
        try
        {
            if (createDirectory) Directory.CreateDirectory(dir);
        }
        catch (Exception ex)
        {
            error = $"Could not create '{dir}': {ex.Message}";
        }
        return dir;
    }

    // Segment check: candidate must live under root. Used for Settings-supplied
    // roots and for validating custom locations remain in-destination.
    public static bool IsInsideRoot(string rootFull, string candidateFull)
    {
        var root = rootFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (root.Length == 0) return false;
        var prefix = root + Path.DirectorySeparatorChar;
        return candidateFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || string.Equals(candidateFull, root, StringComparison.OrdinalIgnoreCase);
    }

    // Windows-hostile filenames, rooted segments, traversal, reserved names,
    // leading dots and trailing dots/spaces — all handled here so callers get
    // a safe single segment. Returns fallback on empty/invalid input.
    public static string SanitizeFileName(string name, string fallback = "download")
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            if (ch == '\0' || Array.IndexOf(invalid, ch) >= 0 || ch == '/' || ch == '\\')
            {
                builder.Append('_');
                continue;
            }
            builder.Append(ch);
        }
        var sanitized = builder.ToString();
        // Strip path-ish prefixes that survived the char scrub.
        var lastColon = sanitized.LastIndexOf(':');
        if (lastColon >= 0) sanitized = sanitized[(lastColon + 1)..];
        sanitized = sanitized.TrimStart('.', ' ');
        sanitized = sanitized.TrimEnd(' ', '.');
        // Belt and braces: kill every ".." sequence so a sanitized name can
        // never traverse anything.
        sanitized = sanitized.Replace("..", "_");
        if (sanitized.Length == 0) return fallback;
        // Reserved device names are not legal on disk.
        foreach (var reserved in ReservedNames)
        {
            if (string.Equals(sanitized.TrimEnd('.').ToUpperInvariant(), reserved, StringComparison.Ordinal)
                || string.Equals(Path.GetFileNameWithoutExtension(sanitized), reserved, StringComparison.OrdinalIgnoreCase))
            {
                sanitized = "_" + sanitized;
                break;
            }
        }
        if (sanitized.Length > 200)
        {
            var ext = Path.GetExtension(sanitized);
            var keep = Math.Max(1, 200 - ext.Length);
            sanitized = sanitized[..keep] + ext;
        }
        return sanitized.Length == 0 ? fallback : sanitized;
    }

    private static readonly string[] ReservedNames =
        ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
         "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];

    // "name (2).ext" next available given what's taken. Used for the explicit
    // fresh-download path; aria2 resume coordinates through .aria2 instead.
    public static string NextFreeName(IReadOnlyCollection<string> taken, string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var ext = Path.GetExtension(fileName);
        var candidate = fileName;
        var n = 1;
        while (taken.Contains(candidate))
        {
            candidate = $"{stem} ({n}){ext}";
            n++;
        }
        return candidate;
    }
}
