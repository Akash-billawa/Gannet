using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Writes a best-effort Windows minidump for the current process using dbghelp.
/// Writes to a temporary file and moves atomically only on non-zero success.
/// </summary>
public static class CrashDumpWriter
{
    private const uint MiniDumpNormal = 0x00000000;
    private const uint MiniDumpWithThreadInfo = 0x00001000;

    public static string? TryWrite(string reportDirectory, string fileName = "crash.dmp")
    {
        if (!OperatingSystem.IsWindows()) return null;
        if (string.IsNullOrWhiteSpace(reportDirectory)) return null;

        var safeName = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "crash.dmp";

        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(reportDirectory);
            var finalPath = Path.Combine(reportDirectory, safeName);
            tempPath = Path.Combine(reportDirectory, $"{safeName}.{Guid.NewGuid():N}.tmp");

            bool written;
            using (var process = Process.GetCurrentProcess())
            using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                written = MiniDumpWriteDump(
                    process.Handle,
                    (uint)process.Id,
                    stream.SafeFileHandle,
                    MiniDumpNormal | MiniDumpWithThreadInfo,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero);
                stream.Flush(flushToDisk: true);
            }

            if (written && File.Exists(tempPath) && new FileInfo(tempPath).Length > 0)
            {
                File.Move(tempPath, finalPath, overwrite: true);
                tempPath = null;
                return finalPath;
            }
        }
        catch
        {
        }
        finally
        {
            if (tempPath is not null)
            {
                try { File.Delete(tempPath); }
                catch { }
            }
        }

        return null;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dbghelp.dll", EntryPoint = "MiniDumpWriteDump", CallingConvention = CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MiniDumpWriteDump(
        IntPtr hProcess,
        uint processId,
        SafeFileHandle hFile,
        uint dumpType,
        IntPtr exceptionParam,
        IntPtr userStreamParam,
        IntPtr callbackParam);
}
