using System.Runtime.InteropServices;
using Gannet.Core.Queues;

namespace Gannet.Core.Schedules;

/// <summary>
/// Win32 power actions, always asInvoker (no elevation demanded). Every import
/// is System32-pinned; a refusal returns Failed cleanly and never crashes.
/// Unit tests use a fake and never invoke this type.
/// </summary>
public sealed class WindowsSystemPowerExecutor : ISystemPowerExecutor
{
    private const uint SeShutdownPrivilege = 19u;
    private const uint TokenAdjustPrivileges = 0x0020u;
    private const uint EwxShutdown = 0x0008u;
    private const uint EwxForce = 0x0004u;

    public Task<PowerActionResult> ExecuteAsync(PostQueueActionKind action, string reason, Guid requestId,
        CancellationToken ct = default)
    {
        if (!OperatingSystem.IsWindows())
            return Task.FromResult(new PowerActionResult(requestId, action, false,
                "Power actions are only available on Windows.", DateTimeOffset.UtcNow));

        try
        {
            var succeeded = action switch
            {
                PostQueueActionKind.ExitApp => ExitApp(),
                PostQueueActionKind.SleepSystem => SetSuspendState(false, false, false),
                PostQueueActionKind.HibernateSystem => SetSuspendState(true, false, false),
                PostQueueActionKind.ShutdownSystem => Shutdown(),
                _ => false
            };
            return Task.FromResult(new PowerActionResult(requestId, action, succeeded,
                succeeded ? null : $"Windows refused the {action} request.", DateTimeOffset.UtcNow));
        }
        catch (Exception ex)
        {
            return Task.FromResult(new PowerActionResult(requestId, action, false, ex.Message, DateTimeOffset.UtcNow));
        }
    }

    private static bool ExitApp()
    {
        Environment.Exit(0);
        return true;
    }

    private static bool Shutdown()
    {
        if (!TryEnableShutdownPrivilege()) return false;
        return ExitWindowsEx(EwxShutdown | EwxForce, 0);
    }

    private static bool TryEnableShutdownPrivilege()
    {
        var process = GetCurrentProcess();
        if (!OpenProcessToken(process, TokenAdjustPrivileges, out var token)) return false;
        try
        {
            if (!LookupPrivilegeValueW(null, "SeShutdownPrivilege", out var luid)) return false;
            var privileges = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = 0x00000002 // SE_PRIVILEGE_ENABLED
            };
            return AdjustTokenPrivileges(token, false, ref privileges,
                Marshal.SizeOf<TOKEN_PRIVILEGES>(), IntPtr.Zero, out _)
                && Marshal.GetLastWin32Error() == 0;
        }
        finally { CloseHandle(token); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    [DllImport("powrprof.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool ExitWindowsEx(uint flags, uint reason);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool LookupPrivilegeValueW(string? systemName, string name, out LUID luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAll,
        ref TOKEN_PRIVILEGES newState, int bufferLength, IntPtr previous, out IntPtr returnLength);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool CloseHandle(IntPtr handle);
}
