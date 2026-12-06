using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32.SafeHandles;

namespace Gannet.Core.Security;

/// <summary>
/// WP-1.3 TOCTOU-resistant path and reparse-point guard (REQ-SEC-009, THR-001, THR-007).
/// Every P/Invoke is System32-pinned. Kernel-resolved final paths are re-checked
/// against the canonical root after the handle is opened.
/// </summary>
public interface ISafeFileGuard
{
    string ValidatePathWithinRoot(string allowedRootDir, string candidatePath);
    void AssertNoReparsePointsInPath(string allowedRootDir, string targetPath);
    FileStream OpenSafeFileStream(string allowedRootDir, string targetPath, FileMode mode, FileAccess access,
        FileShare share, FileOptions options = FileOptions.None);
    void SafeAtomicMove(string allowedRootDir, string sourcePath, string destinationPath, bool overwrite);
}

public sealed class SafeFileGuard : ISafeFileGuard
{
    private const uint FileAttributeReparsePoint = 0x00000400;
    private const uint FileFlagOpenReparsePoint = 0x00200000;

    public string ValidatePathWithinRoot(string allowedRootDir, string candidatePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(allowedRootDir);
        ArgumentException.ThrowIfNullOrWhiteSpace(candidatePath);
        var root = Path.GetFullPath(allowedRootDir);
        var candidate = Path.GetFullPath(candidatePath);
        if (!IsInside(root, candidate))
            throw new SecurityException("Candidate path escapes the allowed root.");
        return candidate;
    }

    public void AssertNoReparsePointsInPath(string allowedRootDir, string targetPath)
    {
        var root = Path.GetFullPath(allowedRootDir);
        var target = ValidatePathWithinRoot(root, targetPath);
        var cursor = root;
        var relative = Path.GetRelativePath(root, target);
        foreach (var segment in relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            cursor = Path.Combine(cursor, segment);
            if (!File.Exists(cursor) && !Directory.Exists(cursor)) break;
            if ((File.GetAttributes(cursor) & FileAttributes.ReparsePoint) != 0)
                throw new SecurityException($"Refusing to traverse reparse point '{cursor}'.");
        }
    }

    public FileStream OpenSafeFileStream(string allowedRootDir, string targetPath, FileMode mode, FileAccess access,
        FileShare share, FileOptions options = FileOptions.None)
    {
        var canonical = ValidatePathWithinRoot(allowedRootDir, targetPath);
        AssertNoReparsePointsInPath(allowedRootDir, canonical);

        var handle = Native.CreateFileW(canonical, access, share, IntPtr.Zero, mode,
            FileFlagOpenReparsePoint | (FileOptionsAsFlags(options)), IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            throw new SecurityException($"CreateFileW failed ({Marshal.GetLastWin32Error()}).");

        var safe = new SafeFileHandle(handle, ownsHandle: true);
        try
        {
            if (!Native.GetFileInformationByHandle(handle, out var info)
                || (info.FileAttributes & FileAttributeReparsePoint) != 0)
                throw new SecurityException("Refusing to open reparse point/symlink.");

            var finalPath = Native.GetFinalPath(handle);
            var normalized = finalPath.StartsWith(@"\\?\", StringComparison.Ordinal) ? finalPath[4..] : finalPath;
            var root = Path.GetFullPath(allowedRootDir);
            if (!IsInside(root, Path.GetFullPath(normalized)))
                throw new SecurityException("Kernel-resolved final path escapes the allowed root.");

            return new FileStream(safe, access, 4096, (options & FileOptions.Asynchronous) != 0);
        }
        catch
        {
            safe.Dispose();
            throw;
        }
    }

    public void SafeAtomicMove(string allowedRootDir, string sourcePath, string destinationPath, bool overwrite)
    {
        var root = Path.GetFullPath(allowedRootDir);
        var source = ValidatePathWithinRoot(root, sourcePath);
        var destination = ValidatePathWithinRoot(root, destinationPath);
        AssertNoReparsePointsInPath(root, source);
        AssertNoReparsePointsInPath(root, destination);
        File.Move(source, destination, overwrite);
    }

    private static bool IsInside(string root, string candidate)
    {
        var withSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(withSep, StringComparison.OrdinalIgnoreCase);
    }

    private static uint FileOptionsAsFlags(FileOptions options)
        => (options & FileOptions.Asynchronous) != 0 ? 0x40000000u : 0u;

    private static class Native
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct FILETIME { public uint Low; public uint High; }

        [StructLayout(LayoutKind.Sequential)]
        internal struct BY_HANDLE_FILE_INFORMATION
        {
            public uint FileAttributes;
            public FILETIME CreationTime;
            public FILETIME LastAccessTime;
            public FILETIME LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        internal static extern IntPtr CreateFileW(string path, FileAccess desiredAccess, FileShare shareMode,
            IntPtr securityAttributes, FileMode creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetFileInformationByHandle(IntPtr handle, out BY_HANDLE_FILE_INFORMATION info);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFinalPathNameByHandleW")]
        private static extern uint GetFinalPathNameByHandleW(IntPtr handle, System.Text.StringBuilder buffer, uint size, uint flags);

        internal static string GetFinalPath(IntPtr handle)
        {
            var sb = new System.Text.StringBuilder(1024);
            var length = GetFinalPathNameByHandleW(handle, sb, (uint)sb.Capacity, 0);
            if (length == 0 || length > sb.Capacity) return string.Empty;
            return sb.ToString();
        }
    }
}
