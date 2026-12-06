namespace Gannet.Core.Engine;

public static class TorrentPreflight
{
    private static readonly IFilesystemInspector DefaultInspector = new DriveInfoFilesystemInspector();

    public static string? CheckFileSystem(
        string? targetPath,
        IReadOnlyList<TorrentFileInfo>? selectedFiles,
        long fallbackBytes,
        long freeSpaceReserveBytes)
        => CheckFileSystem(targetPath, selectedFiles, fallbackBytes, freeSpaceReserveBytes, null);

    // TASK 0.36 (AT-07 / D-025): the filesystem-metadata leg is injectable so
    // unit tests can pin FAT32 / free-space decisions without a real volume.
    public static string? CheckFileSystem(
        string? targetPath,
        IReadOnlyList<TorrentFileInfo>? selectedFiles,
        long fallbackBytes,
        long freeSpaceReserveBytes,
        IFilesystemInspector? inspector)
    {
        if (string.IsNullOrWhiteSpace(targetPath)) return "The target path is empty.";
        // The destination root is NEVER the torrent's root folder: aria2 owns
        // that layout and aborts with error 13 when a folder appears there
        // without a .aria2 control file. Creating it ahead of time would
        // deadlock every multi-file torrent job.
        var root = Path.GetDirectoryName(targetPath);
        if (string.IsNullOrEmpty(root)) return "The save folder is not available.";

        try
        {
            Directory.CreateDirectory(root);
        }
        catch (Exception ex)
        {
            return $"The save folder '{root}' is not available: {ex.Message}";
        }

        try
        {
            var volume = (inspector ?? DefaultInspector).Probe(root);
            if (volume is null) return "The target volume could not be checked: unavailable.";
            var format = volume.Value.DriveFormat ?? "";
            var freeSpace = volume.Value.AvailableFreeSpace;
            var required = fallbackBytes > 0
                ? fallbackBytes
                : selectedFiles?.Sum(f => Math.Max(f.Length, 0)) ?? 0;
            var reserve = freeSpaceReserveBytes;
            if (freeSpace < required + reserve)
                return $"Not enough free space. Needs {required + reserve:N0} bytes, including the {reserve:N0} byte reserve.";

            var fat = IsFatFamily(format);
            // FAT32 (and FAT16) cap a single file at 4 GiB - 1 = 4,294,967,295 bytes.
            const long fatLimit = 4_294_967_295L;
            if (fat)
            {
                if (selectedFiles is { Count: > 0 })
                {
                    if (selectedFiles.Any(f => f.Length > fatLimit))
                        return "A selected file is larger than the FAT32 single-file limit (4 GiB - 1 = 4,294,967,295 bytes). Save to an NTFS or exFAT folder.";
                }
                else if (fallbackBytes > fatLimit)
                {
                    return "The selected file is larger than the FAT32 single-file limit (4 GiB - 1 = 4,294,967,295 bytes). Save to an NTFS or exFAT folder.";
                }
            }
        }
        catch (Exception ex)
        {
            return $"The target volume could not be checked: {ex.Message}";
        }

        // Zero-footprint writability probe (AT-07 / D-025): Directory.CreateDirectory
        // succeeds on an EXISTING folder even when its ACL denies write access, so
        // without this probe the failure would surface mid-download as an opaque
        // aria2 I/O error instead of a clean pre-submission refusal. The probe
        // creates, writes and deletes one 1-byte sentinel file; nothing is left behind.
        if (TryProbeWritableFolder(root, out var writeError)) return writeError;

        static string? ReservedComponentError(string component)
        {
            // Windows per-component segment limit (NTFS/FAT32): 255 UTF-16 code units.
            if (component.Length > 255)
                return $"The selected path component is too long ({component.Length} characters). Individual path segments are limited to 255 characters.";
            if (component is "." or "..") return "The selected path contains a traversal component.";
            if (component.Length == 0) return "The selected path contains an empty component.";
            if (component != component.Trim()) return $"The selected path component '{component}' has leading or trailing whitespace.";
            if (component.EndsWith(' ') || component.EndsWith('.')) return $"The selected path component '{component}' ends with a space or dot.";
            if (component.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || component.IndexOfAny(new[] { '/', '\\', '\0' }) >= 0)
                return $"The selected path component '{component}' contains a reserved or illegal character.";
            var name = Path.GetFileNameWithoutExtension(component);
            if (string.Equals(name.ToUpperInvariant(), "CON", StringComparison.Ordinal)
                || string.Equals(name.ToUpperInvariant(), "PRN", StringComparison.Ordinal)
                || string.Equals(name.ToUpperInvariant(), "AUX", StringComparison.Ordinal)
                || string.Equals(name.ToUpperInvariant(), "NUL", StringComparison.Ordinal))
                return $"The selected path component '{component}' uses a reserved Windows name.";
            for (var i = 1; i <= 9; i++)
            {
                if (string.Equals(name.ToUpperInvariant(), "COM" + i, StringComparison.Ordinal)
                    || string.Equals(name.ToUpperInvariant(), "LPT" + i, StringComparison.Ordinal))
                    return $"The selected path component '{component}' uses a reserved Windows name.";
            }
            return null;
        }

        if (selectedFiles is { Count: > 0 })
        {
            foreach (var file in selectedFiles)
            {
                if (string.IsNullOrWhiteSpace(file.Path)) return $"File index {file.Index} has an empty path.";
                var components = file.Path.Split('/');
                foreach (var component in components)
                {
                    if (ReservedComponentError(component) is { } componentError) return componentError;
                }
            }
        }

        var targetFileName = Path.GetFileName(targetPath);
        var fileNameError = ReservedComponentError(targetFileName);
        if (fileNameError is not null) return fileNameError;

        // Windows MAX_PATH limit: creating a path exceeding 259 characters
        // requires opt-in long paths (Gannet.Shell, the aria2 payload engine and
        // this .NET build are all long-path unaware - see the TASK 0.24
        // runtime investigation). Estimate the LONGEST final absolute path a
        // torrent job would touch, in UTF-16 code units, without touching the
        // filesystem: <save dir>\<payload root> for every row, plus one level of
        // torrent members for multi-file payloads.
        var rootPath = Path.GetDirectoryName(targetPath)!;
        var sep = Path.DirectorySeparatorChar.ToString();
        var saveDir = rootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var estimatedLength = saveDir.Length + sep.Length + targetFileName.Length;
        if (selectedFiles is { Count: > 0 })
        {
            foreach (var file in selectedFiles)
            {
                var member = file.Path.Replace('/', Path.DirectorySeparatorChar)
                    .Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar)
                    .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (member.Length == 0) continue;
                // A single-file torrent's member IS the payload root itself.
                var isSingleFileRoot = selectedFiles.Count == 1
                    && string.Equals(member, targetFileName, StringComparison.OrdinalIgnoreCase);
                var candidate = isSingleFileRoot
                    ? saveDir.Length + sep.Length + member.Length
                    : saveDir.Length + sep.Length + targetFileName.Length + sep.Length + member.Length;
                if (candidate > estimatedLength) estimatedLength = candidate;
            }
        }
        if (estimatedLength > 259)
            return $"The target path is too long ({estimatedLength} characters). Use a shorter save folder or file name.";
        return null;
    }

    // FAT32/FAT16/FAT12/VFAT cap a single file at 4 GiB - 1 = 4,294,967,295 bytes.
    // exFAT and NTFS have no such cap. Recognized explicitly so "exFAT" can never
    // match a naive "starts with/contains FAT" test.
    private static bool IsFatFamily(string format)
        => format.Equals("FAT", StringComparison.OrdinalIgnoreCase)
            || format.Equals("FAT12", StringComparison.OrdinalIgnoreCase)
            || format.Equals("FAT16", StringComparison.OrdinalIgnoreCase)
            || format.Equals("FAT32", StringComparison.OrdinalIgnoreCase)
            || format.Equals("VFAT", StringComparison.OrdinalIgnoreCase);

    // Zero-footprint writability probe (AT-07 / D-025): create + write + delete
    // one 1-byte sentinel file in `root`. Returns true with `error` set when the
    // folder refuses the write (ACL-deny, read-only, or inaccessible). Honest,
    // deterministic refusal BEFORE engine submission instead of an unhandled
    // UnauthorizedAccessException or a mid-download I/O failure.
    private static bool TryProbeWritableFolder(string root, out string? error)
    {
        error = null;
        var probe = Path.Combine(root, ".gannet-preflight-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(probe, new byte[] { 0x00 });
            File.Delete(probe);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or NotSupportedException)
        {
            try { if (File.Exists(probe)) File.Delete(probe); } catch { }
            error = $"The destination folder is not writable: '{root}'. Access is denied or the folder is read-only ({ex.Message}).";
            return true;
        }
    }
}