using System.Runtime.InteropServices;

namespace Gannet.Core.Security;

/// <summary>
/// WP-1.3 process DLL-search hardening (REQ-SEC-013, THR-011). Idempotent.
/// </summary>
public static class ProcessHardening
{
    private const uint LoadLibrarySearchSystem32 = 0x00000800;
    private const uint LoadLibrarySearchApplicationDir = 0x00000200;
    private static int _applied;

    public static bool ApplySafeDllSearchOrder()
    {
        if (Interlocked.Exchange(ref _applied, 1) == 1) return true;
        try
        {
            if (!Native.SetDefaultDllDirectories(LoadLibrarySearchSystem32 | LoadLibrarySearchApplicationDir)) return false;
            return Native.SetDllDirectoryW(string.Empty);
        }
        catch (Exception)
        {
            Volatile.Write(ref _applied, 0);
            return false;
        }
    }

    private static class Native
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetDefaultDllDirectories(uint directoryFlags);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SetDllDirectoryW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetDllDirectoryW(string path);
    }
}
