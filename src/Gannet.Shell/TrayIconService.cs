using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

// Shell notification-area icon without WinForms: embedded app.ico pixels become
// a 32bpp alpha HICON via CreateIconIndirect, a hidden HWND receives Explorer
// callbacks, and the tray menu is shown natively via Win32 TrackPopupMenuEx so
// it works reliably even when the WPF MainWindow is hidden to the tray.
namespace Gannet.Shell;

internal sealed class TrayIconService : IDisposable
{
    private const int NimAdd = 0;
    private const int NimDelete = 2;
    private const int NimModify = 1;
    private const int NifMessage = 0x0001;
    private const int NifIcon = 0x0002;
    private const int NifTip = 0x0004;
    private const uint TrayCallbackRaw = 0x8000u + 0x20; // WM_APP range
    private const int TrayCallback = unchecked((int)TrayCallbackRaw);
    private const uint CmdOpen = 1;
    private const uint CmdDropTarget = 2;
    private const uint CmdCloseToTray = 3;
    private const uint CmdQuit = 4;
    private const uint CmdPendingNotifications = 5;

    public event Action? ShowRequested;
    public event Action<bool>? DropTargetToggled;
    public event Action<bool>? CloseToTrayToggled;
    public event Action? QuitRequested;

    private IntPtr _hIcon;
    private HwndSource? _source;
    private bool _dropChecked;
    private bool _cttChecked;
    private bool _added;
    private bool _visible;
    private bool _menuOpen;
    private int _pendingNotifications;
    private readonly uint _taskbarCreatedMsg;

    public TrayIconService(bool dropVisible, bool closeToTray, bool lightTheme = false)
    {
        _dropChecked = dropVisible;
        _cttChecked = closeToTray;
        _taskbarCreatedMsg = RegisterWindowMessage("TaskbarCreated");
        BuildMessageWindow();
        _hIcon = TrayIconImage.CreateHIcon(lightTheme);
        var data = new NotifyIconData
        {
            cbSize = Marshal.SizeOf<NotifyIconData>(),
            hWnd = _source!.Handle,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = TrayCallback,
            hIcon = _hIcon,
            szTip = Strings.Get("tray-tip")
        };
        _added = Shell_NotifyIcon(NimAdd, ref data);
        Strings.LanguageChanged += OnLanguageChanged;
        _visible = _added;
    }

    private void OnLanguageChanged()
    {
        SetTip(Strings.Get("tray-tip"));
    }

    public bool Visible => _visible;
    public bool IsAdded => _added;
    public int PendingNotificationCount => _pendingNotifications;

    public void SetPendingNotifications(int count)
    {
        var newCount = Math.Max(0, count);
        if (newCount == _pendingNotifications) return;
        _pendingNotifications = newCount;
        string baseTip;
        try { baseTip = Strings.Get("tray-tip"); } catch { baseTip = "Gannet"; }
        var text = newCount > 0
            ? $"{baseTip} — {BackgroundNotificationQueue.FormatLocalizedOr("notifications-waiting-count", "{0} notification(s) waiting", newCount)}"
            : baseTip;
        try { SetTip(text); } catch { }
    }

    public void SetVisible(bool visible)
    {
        if (_source is null) return;
        if (visible && !_added)
        {
            var addData = NewIconData();
            _added = Shell_NotifyIcon(NimAdd, ref addData);
        }
        else if (!visible && _added)
        {
            var delData = NewIconData();
            _added = !Shell_NotifyIcon(NimDelete, ref delData);
        }
        _visible = _added;
    }

    public void SetTip(string text)
    {
        if (!_added) return;
        var data = NewIconData();
        data.szTip = text;
        data.uFlags |= NifTip;
        Shell_NotifyIcon(NimModify, ref data);
    }

    public void UpdateTheme(bool lightTheme)
    {
        var nextIcon = TrayIconImage.CreateHIcon(lightTheme);
        if (nextIcon == IntPtr.Zero) return;
        var oldIcon = _hIcon;
        _hIcon = nextIcon;
        if (_added && _source is not null)
        {
            var data = NewIconData();
            Shell_NotifyIcon(NimModify, ref data);
        }
        if (oldIcon != IntPtr.Zero) DestroyIcon(oldIcon);
    }

    public void SetDropTargetChecked(bool value)
    {
        _dropChecked = value;
    }

    public void SetCloseToTrayChecked(bool value)
    {
        _cttChecked = value;
    }

    // Smoke path: mirrors a real click on the tray menu's Close-to-tray item.
    public void PerformCloseToTrayToggle()
    {
        SetCloseToTrayChecked(!_cttChecked);
        CloseToTrayToggled?.Invoke(_cttChecked);
    }

    private NotifyIconData NewIconData() => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(),
        hWnd = _source!.Handle,
        uID = 1,
        uFlags = NifMessage | NifIcon,
        uCallbackMessage = TrayCallback,
        hIcon = _hIcon
    };

    private void BuildMessageWindow()
    {
        var parameters = new HwndSourceParameters("Gannet.Tray.Icon")
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, never shown
            PositionX = -32000,
            PositionY = -32000,
            Width = 0,
            Height = 0
        };
        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            var data = NewIconData();
            data.szTip = Strings.Get("tray-tip");
            data.uFlags |= NifTip;
            _added = Shell_NotifyIcon(NimAdd, ref data);
            _visible = _added;
            return IntPtr.Zero;
        }
        if ((uint)msg != TrayCallbackRaw)
        {
            // WM_CONTEXTMENU arrives from Explorer on right-click in Win10+.
            if (msg == 0x007B)
            {
                ShowTrayMenu();
                handled = true;
                return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        switch ((uint)lParam.ToInt64() & 0xFFFF)
        {
            case 0x0202: // WM_LBUTTONUP
            case 0x0203: // WM_LBUTTONDBLCLK
                ShowRequested?.Invoke();
                handled = true;
                break;
            case 0x0205: // WM_RBUTTONUP
                ShowTrayMenu();
                handled = true;
                break;
        }
        return IntPtr.Zero;
    }

    public void ShowBalloon(string title, string text, int timeoutMs = 3000)
    {
        if (!_added || _source is null) return;
        var data = NewIconData();
        data.uFlags |= 0x0010; // NIF_INFO
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = 1; // NIIF_INFO
        data.uTimeoutOrVersion = (uint)timeoutMs;
        Shell_NotifyIcon(NimModify, ref data);
    }

    internal IntPtr BuildPopupMenu()
    {
        var hMenu = CreatePopupMenu();
        if (hMenu == IntPtr.Zero) return IntPtr.Zero;
        const uint mfString = 0x0000;
        const uint mfChecked = 0x0008;
        const uint mfSeparator = 0x0800;

        if (_pendingNotifications > 0)
        {
            AppendMenuW(
                hMenu,
                mfString,
                (UIntPtr)CmdPendingNotifications,
                BackgroundNotificationQueue.FormatLocalizedOr("notifications-waiting-count", "{0} notification(s) waiting", _pendingNotifications));
        }
        AppendMenuW(hMenu, mfString, (UIntPtr)CmdOpen, Strings.Get("tray-open"));
        AppendMenuW(hMenu, mfString | (_dropChecked ? mfChecked : 0u), (UIntPtr)CmdDropTarget, Strings.Get("tray-drop-target"));
        AppendMenuW(hMenu, mfString | (_cttChecked ? mfChecked : 0u), (UIntPtr)CmdCloseToTray, Strings.Get("tray-close-to-tray"));
        AppendMenuW(hMenu, mfSeparator, UIntPtr.Zero, null);
        AppendMenuW(hMenu, mfString, (UIntPtr)CmdQuit, Strings.Get("tray-quit"));
        SetMenuDefaultItem(hMenu, 0, true);
        return hMenu;
    }

    private void ShowTrayMenu()
    {
        if (_source is null || _menuOpen) return;
        _menuOpen = true;
        var hMenu = BuildPopupMenu();
        if (hMenu == IntPtr.Zero)
        {
            _menuOpen = false;
            return;
        }
        uint cmd = 0;
        try
        {
            const uint tpmRightButton = 0x0002;
            const uint tpmNonotify = 0x0080;
            const uint tpmReturnCmd = 0x0100;

            GetCursorPos(out var pt);
            SetForegroundWindow(_source.Handle);
            cmd = TrackPopupMenuEx(hMenu, tpmRightButton | tpmNonotify | tpmReturnCmd, pt.X, pt.Y, _source.Handle, IntPtr.Zero);
            PostMessageW(_source.Handle, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            DestroyMenu(hMenu);
            _menuOpen = false;
        }

        switch (cmd)
        {
            case CmdPendingNotifications:
            case CmdOpen:
                ShowRequested?.Invoke();
                break;
            case CmdDropTarget:
                SetDropTargetChecked(!_dropChecked);
                DropTargetToggled?.Invoke(_dropChecked);
                break;
            case CmdCloseToTray:
                SetCloseToTrayChecked(!_cttChecked);
                CloseToTrayToggled?.Invoke(_cttChecked);
                break;
            case CmdQuit:
                QuitRequested?.Invoke();
                break;
        }
    }

    public void Dispose()
    {
        Strings.LanguageChanged -= OnLanguageChanged;
        if (_added)
        {
            var delData = NewIconData();
            Shell_NotifyIcon(NimDelete, ref delData);
        }
        _added = false;
        _visible = false;
        if (_hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }
        _source?.Dispose();
        _source = null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public uint uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreateIconIndirect(ref IconInfo iconInfo);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateBitmap(int nWidth, int nHeight, uint cPlanes, uint cBitsPerPel, byte[] lpvBits);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct IconInfo
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenuW(IntPtr hMenu, uint uFlags, UIntPtr uIDNewItem, string? lpNewItem);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetMenuDefaultItem(IntPtr hMenu, uint uItem, [MarshalAs(UnmanagedType.Bool)] bool fByPos);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr hMenu, uint fuFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool DestroyMenu(IntPtr hMenu);

    // Loads pack://application:,,,/app.ico or app-light.ico (or falls back to
    // runtime-drawn pixels) and builds a real 32bpp alpha HICON via CreateIconIndirect.
    internal static class TrayIconImage
    {
        public static IntPtr CreateHIcon(bool lightTheme = false)
        {
            const int size = 32;
            var px = new byte[size * size * 4]; // top-down BGRA
            if (!TryLoadEmbeddedIconPixels(px, size, lightTheme))
            {
                var bg = lightTheme ? ((byte)240, (byte)240, (byte)240) : ((byte)22, (byte)27, (byte)34);
                var fg = lightTheme ? ((byte)5, (byte)5, (byte)5) : ((byte)63, (byte)185, (byte)80);
                var tr = lightTheme ? ((byte)96, (byte)104, (byte)112) : ((byte)139, (byte)148, (byte)158);
                foreach (var (x0, y0, x1, y1, color, kind) in new (int, int, int, int, (byte, byte, byte), string)[]
                {
                    (0, 0, 31, 31, bg, "disc"),
                    (15, 6, 16, 20, fg, "vline"),
                    (10, 13, 10, 14, fg, "vseg"),
                    (22, 13, 22, 14, fg, "vseg"),
                    (8, 24, 23, 25, tr, "tline")
                })
                {
                    Paint(px, size, x0, y0, x1, y1, color, kind);
                }
            }

            var andMask = new byte[size * 4];
            var hColor = CreateBitmap(size, size, 1, 32, px);
            var hMask = CreateBitmap(size, size, 1, 1, andMask);
            if (hColor == IntPtr.Zero || hMask == IntPtr.Zero)
            {
                if (hColor != IntPtr.Zero) DeleteObject(hColor);
                if (hMask != IntPtr.Zero) DeleteObject(hMask);
                return IntPtr.Zero;
            }
            try
            {
                var info = new IconInfo { fIcon = true, hbmMask = hMask, hbmColor = hColor };
                return CreateIconIndirect(ref info);
            }
            finally
            {
                DeleteObject(hColor);
                DeleteObject(hMask);
            }
        }

        private static bool TryLoadEmbeddedIconPixels(byte[] px, int size, bool lightTheme)
        {
            try
            {
                var uri = lightTheme
                    ? new Uri("pack://application:,,,/app-light.ico")
                    : new Uri("pack://application:,,,/app.ico");
                var info = Application.GetResourceStream(uri);
                if (info?.Stream is null) return false;
                using var stream = info.Stream;
                var decoder = new System.Windows.Media.Imaging.IconBitmapDecoder(
                    stream,
                    System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
                    System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
                var frame = decoder.Frames
                    .OrderBy(f => Math.Abs(f.PixelWidth - size))
                    .FirstOrDefault();
                if (frame is null) return false;
                System.Windows.Media.Imaging.BitmapSource source = frame;
                if (frame.PixelWidth != size || frame.PixelHeight != size)
                {
                    source = new System.Windows.Media.Imaging.TransformedBitmap(
                        frame,
                        new System.Windows.Media.ScaleTransform((double)size / frame.PixelWidth, (double)size / frame.PixelHeight));
                }
                if (source.Format != System.Windows.Media.PixelFormats.Bgra32)
                {
                    source = new System.Windows.Media.Imaging.FormatConvertedBitmap(
                        source, System.Windows.Media.PixelFormats.Bgra32, null, 0);
                }
                source.CopyPixels(px, size * 4, 0);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void Paint(byte[] px, int size, int x0, int y0, int x1, int y1, (byte b, byte g, byte r) c, string kind)
        {
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var inside = kind switch
                {
                    "disc" => Math.Sqrt(Math.Pow(x - 15.5, 2) + Math.Pow(y - 15.5, 2)) <= 15.5,
                    "vline" => x >= x0 && x <= x1 && y >= y0 && y <= y1,
                    "vseg" => x >= x0 && x <= x1 && y >= y0 && y <= y1,
                    "tline" => x >= x0 && x <= x1 && y >= y0 && y <= y1,
                    _ => false
                };
                if (!inside) continue;
                var i = (y * size + x) * 4;
                px[i] = c.b;
                px[i + 1] = c.g;
                px[i + 2] = c.r;
                px[i + 3] = 255;
            }
        }
    }
}
