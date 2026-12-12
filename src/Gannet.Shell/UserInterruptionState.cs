using System;
using System.Runtime.InteropServices;

namespace Gannet.Shell;

internal enum UserInterruptionKind
{
    None,
    FullScreen,
    Presentation,
    Busy,
    DoNotDisturb
}

internal interface IUserInterruptionStateProvider
{
    UserInterruptionKind GetState();
}

internal static class UserInterruptionMapping
{
    // QUERY_USER_NOTIFICATION_STATE is 1-based:
    // 1 NOT_PRESENT, 2 BUSY, 3 RUNNING_D3D_FULL_SCREEN, 4 PRESENTATION_MODE,
    // 5 ACCEPTS_NOTIFICATIONS, 6 QUIET_TIME, 7 APP.
    public static UserInterruptionKind FromQuns(int quns) => quns switch
    {
        2 => UserInterruptionKind.Busy,
        3 => UserInterruptionKind.FullScreen,
        4 => UserInterruptionKind.Presentation,
        6 => UserInterruptionKind.DoNotDisturb,
        // 7 (APP) means a Store-style app owns the screen: treat it as busy.
        7 => UserInterruptionKind.Busy,
        // 1 (NOT_PRESENT) and 5 (ACCEPTS_NOTIFICATIONS) are the normal desktop.
        // An unknown value must not silence notifications.
        _ => UserInterruptionKind.None
    };

    public static UserInterruptionKind Combine(UserInterruptionKind qunsState, bool foregroundCoversMonitor)
    {
        if (qunsState != UserInterruptionKind.None)
        {
            return qunsState;
        }

        return foregroundCoversMonitor ? UserInterruptionKind.FullScreen : UserInterruptionKind.None;
    }
}

internal sealed class WindowsUserInterruptionStateProvider : IUserInterruptionStateProvider
{
    private const uint MONITOR_DEFAULTTONEAREST = 2;

    public UserInterruptionKind GetState()
    {
        try
        {
            int quns = 0;
            int hr = SHQueryUserNotificationState(out quns);
            var fromQuns = hr == 0 ? UserInterruptionMapping.FromQuns(quns) : UserInterruptionKind.None;
            return UserInterruptionMapping.Combine(fromQuns, ForegroundCoversMonitor());
        }
        catch
        {
            return UserInterruptionKind.None;
        }
    }

    private static bool ForegroundCoversMonitor()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == (uint)Environment.ProcessId)
        {
            return false;
        }

        if (!GetWindowRect(hwnd, out RECT rect))
        {
            return false;
        }

        var hMonitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (hMonitor == IntPtr.Zero)
        {
            return false;
        }

        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(hMonitor, ref mi))
        {
            return false;
        }

        return rect.Left == mi.rcMonitor.Left
            && rect.Top == mi.rcMonitor.Top
            && rect.Right == mi.rcMonitor.Right
            && rect.Bottom == mi.rcMonitor.Bottom;
    }

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}
