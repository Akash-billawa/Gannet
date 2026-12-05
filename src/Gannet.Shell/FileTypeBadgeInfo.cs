using System.IO;

namespace Gannet.Shell;

/// <summary>
/// Presentation metadata for the file-type badge in the Download File Info dialog.
/// </summary>
public sealed record FileTypeBadgeInfo(string Label, string Tooltip, string Kind);

/// <summary>
/// Pure extension-based file-type classification helper for <see cref="FileTypeBadgeInfo"/>.
/// </summary>
public static class FileTypeBadge
{
    private static readonly FileTypeBadgeInfo Fallback =
        new("FILE", "Unrecognised file type", "other");

    private static readonly Dictionary<string, FileTypeBadgeInfo> ExtensionMap = BuildMap();

    /// <summary>
    /// Classifies <paramref name="fileName"/> purely by its file extension without I/O.
    /// </summary>
    public static FileTypeBadgeInfo For(string? fileName)
    {
        var ext = Path.GetExtension((fileName ?? string.Empty).Trim()).Trim().ToLowerInvariant();
        if (ext.Length == 0)
        {
            return Fallback;
        }

        return ExtensionMap.TryGetValue(ext, out var info) ? info : Fallback;
    }

    private static Dictionary<string, FileTypeBadgeInfo> BuildMap()
    {
        var map = new Dictionary<string, FileTypeBadgeInfo>(StringComparer.OrdinalIgnoreCase);

        void Register(string label, string tooltip, string kind, params string[] extensions)
        {
            var info = new FileTypeBadgeInfo(label, tooltip, kind);
            foreach (var ext in extensions)
            {
                map[ext] = info;
            }
        }

        Register("PPT", "PowerPoint presentation", "presentation", ".ppt", ".pptx", ".pps", ".ppsx");
        Register("DOC", "Word document", "document", ".doc", ".docx");
        Register("XLS", "Spreadsheet", "spreadsheet", ".xls", ".xlsx", ".csv");
        Register("PDF", "PDF document", "pdf", ".pdf");
        Register("ISO", "Disc image", "disc", ".iso", ".img");
        Register("TXT", "Plain text document", "text", ".txt", ".md", ".log", ".rtf");
        Register("IMG", "Image", "image", ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".svg");
        Register("GIF", "Animated image / sticker", "sticker", ".gif");
        Register("VID", "Video", "video", ".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v");
        Register("AUD", "Audio / music", "audio", ".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".opus");
        Register("APK", "Android installer", "installer-android", ".apk");
        Register("EXE", "Windows installer", "installer-windows", ".exe", ".msi", ".msix");
        Register("DMG", "macOS installer", "installer-mac", ".dmg", ".pkg");
        Register("APP", "macOS application", "installer-mac", ".app");
        Register("DEB", "Linux package", "installer-linux", ".deb", ".rpm", ".appimage");
        Register("ZIP", "Archive", "archive", ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".jar", ".epub", ".ova");
        Register("TOR", "Torrent metadata", "torrent", ".torrent");

        return map;
    }
}
