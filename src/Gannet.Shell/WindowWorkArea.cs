using System.Runtime.InteropServices;
using System.Windows;

namespace Gannet.Shell;

// Clamps a window fully inside the work area of the monitor it is on.
// WPF's CenterOwner can place a window partially off-screen when the owner
// sits near a monitor edge or spans multiple monitors; this helper runs
// before first paint and shifts the window only as much as needed.
internal static class WindowWorkArea
{
    private const int MonitorDefaultToNearest = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int CbSize;
        public RECT RcMonitor;
        public RECT RcWork;
        public int DwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int dwFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT lpRect);

    // Returns the work area in DIPs for the monitor that contains the window.
    public static Rect WorkAreaDips(IntPtr hwnd)
    {
        const double fallback = 1.0;
        var info = new MONITORINFO { CbSize = Marshal.SizeOf<MONITORINFO>() };
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
            return new Rect(0, 0, SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);

        var source = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
        double scale = fallback;
        if (source?.CompositionTarget is not null)
        {
            scale = source.CompositionTarget.TransformToDevice.M11;
        }
        if (scale <= 0) scale = fallback;
        return new Rect(info.RcWork.Left / scale, info.RcWork.Top / scale,
            (info.RcWork.Right - info.RcWork.Left) / scale,
            (info.RcWork.Bottom - info.RcWork.Top) / scale);
    }

    // Reposition the window so its full content is inside the work area.
    // Never scales content; shifts only as far as required.
    public static void ClampIntoView(Window window, FrameworkElement content, double windowWidth)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        // Force a measure pass so the content's height is known before the
        // window is positioned (SizeToContent resolves the actual size).
        content.Measure(new Size(windowWidth, double.PositiveInfinity));
        var height = Math.Max(content.DesiredSize.Height, 120);
        var width = windowWidth;

        var work = WorkAreaDips(hwnd);
        double left = window.Left, top = window.Top;
        if (double.IsNaN(left) || double.IsNaN(top))
        {
            left = work.Left + (work.Width - width) / 2;
            top = work.Top + (work.Height - height) / 2;
        }
        left = Math.Min(Math.Max(left, work.Left), work.Right - width);
        if (left < work.Left) left = work.Left; // window wider than the work area
        top = Math.Min(Math.Max(top, work.Top), work.Bottom - height);
        if (top < work.Top) top = work.Top;
        window.Left = left;
        window.Top = top;
    }
}
