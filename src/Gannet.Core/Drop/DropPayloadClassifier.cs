using System.Text.RegularExpressions;
using Gannet.Core.Engine;

namespace Gannet.Core.Drop;

// Why a payload offered to the drop basket was rejected. None means accepted.
public enum DropRejection
{
    None = 0,
    // A File Info dialog is open; every payload is refused until it is dismissed.
    PendingDialog,
    // Text payload contains no http(s) URL.
    NotADownloadLink,
    // Text payload names a scheme the basket refuses (ftp://, smb://, ...).
    UnsupportedScheme,
    // FileDrop is only .url shortcuts and none carries a usable http(s) link.
    ShortcutWithoutLink,
    // FileDrop lists at least one path that no longer exists.
    MissingFile,
    // FileDrop lists a directory; recursive folder import is out of scope.
    FolderInDrop,
    // Nothing usable in the payload at all.
    EmptyPayload
}

// Result of classifying a payload offered to the drop basket or the main list.
// Accepted means exactly one of Url/Files is set: a link for the Add flow or a
// list of existing local files for the copy flow. Detail is a user-facing
// note (accepted with skips) or, on rejection, the reason for it.
public sealed record DropClassification(
    string? Url,
    IReadOnlyList<string>? Files,
    DropRejection Rejection,
    string? Detail)
{
    public bool Accepted => Rejection == DropRejection.None && (Url is not null || Files is { Count: > 0 });

    private static DropClassification ForLink(string url) => new(url, null, DropRejection.None, null);
    private static DropClassification ForFiles(IReadOnlyList<string> files, string? detail) =>
        new(null, files, DropRejection.None, detail);
    private static DropClassification Reject(DropRejection rejection, string detail) =>
        new(null, null, rejection, detail);
}

// Pure payload classifier shared by the floating basket and the main list's
// own drag-over path, so both apply the same accept/reject rules. The shell
// maps OLE IDataObject payloads onto (text, paths) and renders the verdict.
public static class DropPayloadClassifier
{
    public static DropClassification Classify(string? text, IReadOnlyList<string>? paths, bool pendingFileInfoDialog)
    {
        if (pendingFileInfoDialog)
        {
            return Reject(DropRejection.PendingDialog,
                "Finish the pending File Info dialog before adding another item.");
        }

        // 1. A usable http(s) link in the text payload wins over everything else,
        //    mirroring the existing "URL takes precedence" intake contract.
        if (!string.IsNullOrWhiteSpace(text) && ClipboardUrlExtractor.TryExtractFirst(text, out var url))
        {
            return ForLink(url);
        }

        // 2. File payload. The basket never partially processes a drop: it is
        //    either fully accepted (all items must be existing regular files or
        //    shortcuts) or fully rejected with a specific reason.
        if (paths is { Count: > 0 })
        {
            if (paths.Any(Directory.Exists))
            {
                return Reject(DropRejection.FolderInDrop,
                    "Folders can't be dropped here. Drop the files inside the folder instead.");
            }
            var missing = paths.FirstOrDefault(path => !File.Exists(path));
            if (missing is not null)
            {
                return Reject(DropRejection.MissingFile,
                    $"The file '{Path.GetFileName(missing)}' no longer exists. Drop it again from Explorer.");
            }
            var regular = paths.Where(path => !IsUrlShortcut(path)).ToList();
            if (regular.Count > 0)
            {
                var skipped = paths.Count - regular.Count;
                return ForFiles(regular,
                    skipped > 0
                        ? $"{skipped} .url shortcut(s) skipped. Drop a shortcut on its own to open its link."
                        : null);
            }
            foreach (var shortcut in paths)
            {
                if (TryReadUrlShortcut(shortcut) is { } target)
                {
                    return ForLink(target);
                }
            }
            return Reject(DropRejection.ShortcutWithoutLink,
                "That .url shortcut doesn't contain a readable HTTP/HTTPS link.");
        }

        // 3. Text without a usable link: say exactly why.
        if (!string.IsNullOrWhiteSpace(text))
        {
            // Any absolute-URI scheme marker (http:, ftp://, smb://).
            // Single letters are excluded so a Windows drive letter ("C:\")
            // is reported as plain text, not as a scheme.
            var scheme = Regex.Match(
                text.Trim(),
                @"^([a-zA-Z][a-zA-Z0-9+.-]{1,31}):",
                RegexOptions.IgnoreCase,
                TimeSpan.FromMilliseconds(200));
            if (scheme.Success)
            {
                var name = scheme.Groups[1].Value.ToLowerInvariant();
                return Reject(DropRejection.UnsupportedScheme,
                    $"'{name}://' links are not accepted by the basket, which handles HTTP, HTTPS and magnet only. Add this one manually with a configured connection.");
            }
            return Reject(DropRejection.NotADownloadLink,
                "That text is not a download link. Drop an HTTP/HTTPS link or a file from Explorer.");
        }

        return Reject(DropRejection.EmptyPayload,
            "That item isn't a supported download. Drag an HTTP/HTTPS link, a .url shortcut, or a file from Explorer.");
    }

    private static DropClassification ForLink(string url) => new(url, null, DropRejection.None, null);
    private static DropClassification ForFiles(IReadOnlyList<string> files, string? detail) =>
        new(null, files, DropRejection.None, detail);
    private static DropClassification Reject(DropRejection rejection, string detail) =>
        new(null, null, rejection, detail);

    private static bool IsUrlShortcut(string path) =>
        string.Equals(Path.GetExtension(path), ".url", StringComparison.OrdinalIgnoreCase);

    // Unreadable shortcuts (locked, non-INI content, missing URL= line) yield
    // null so the caller surfaces one rejection reason instead of guessing.
    private static string? TryReadUrlShortcut(string path)
    {
        try
        {
            foreach (var line in File.ReadAllLines(path))
            {
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)
                    && ClipboardUrlExtractor.TryExtractFirst(line[4..].Trim(), out var target))
                {
                    return target;
                }
            }
        }
        catch (Exception)
        {
            // Locked or malformed shortcut: treated as "no usable link".
        }
        return null;
    }
}
