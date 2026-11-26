using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;

// Shell notification-area icon without WinForms: hand-built 32bpp ICO bytes
// become the HICON, a message-only HWND receives the callback messages, and
// the tray menu is a floating WPF ContextMenu.
namespace ReaDM.Shell;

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

    public event Action? ShowRequested;
    public event Action<bool>? DropTargetToggled;
    public event Action<bool>? CloseToTrayToggled;
    public event Action? QuitRequested;

    private IntPtr _hIcon;
    private HwndSource? _source;
    private ContextMenu? _menu;
    private MenuItem? _dropItem;
    private MenuItem? _cttItem;
    private bool _dropChecked;
    private bool _cttChecked;
    private bool _added;
    private bool _visible;

    public TrayIconService(bool dropVisible, bool closeToTray)
    {
        _dropChecked = dropVisible;
        _cttChecked = closeToTray;
        BuildMessageWindow();
        _hIcon = TrayIconImage.CreateHIcon();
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
        BuildMenu();
        Strings.LanguageChanged += OnLanguageChanged;
        _visible = _added;
    }

    private void OnLanguageChanged()
    {
        // The tray menu is built in code, so it rebuilds itself on a language
        // switch instead of keeping the old headers. If open, wait for close to avoid flicker.
        if (_menu is null) return;
        if (_menu.IsOpen)
        {
            RoutedEventHandler? onClosed = null;
            onClosed = (_, _) =>
            {
                if (_menu is not null) _menu.Closed -= onClosed;
                BuildMenu();
                SetTip(Strings.Get("tray-tip"));
            };
            _menu.Closed += onClosed;
            return;
        }
        BuildMenu();
        SetTip(Strings.Get("tray-tip"));
    }

    public bool Visible => _visible;
    public bool IsAdded => _added;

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

    public void SetDropTargetChecked(bool value)
    {
        _dropChecked = value;
        if (_dropItem is { } item) item.IsChecked = value;
    }

    public void SetCloseToTrayChecked(bool value)
    {
        _cttChecked = value;
        if (_cttItem is { } item) item.IsChecked = value;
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
        var parameters = new HwndSourceParameters("ReaDM.Tray.Icon")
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

    private void ShowTrayMenu()
    {
        if (_menu is null) return;
        var anchor = new FrameworkElement { Width = 0, Height = 0 };
        _menu.PlacementTarget = anchor;
        _menu.Placement = PlacementMode.MousePoint;
        _menu.IsOpen = true;
    }

    private void BuildMenu()
    {
        var open = new MenuItem
        {
            Header = Strings.Get("tray-open"),
            FontWeight = FontWeights.Bold
        };
        open.Click += (_, _) => ShowRequested?.Invoke();

        _dropItem = new MenuItem
        {
            Header = Strings.Get("tray-drop-target"),
            IsCheckable = true,
            IsChecked = _dropChecked
        };
        _dropItem.Click += (_, _) => DropTargetToggled?.Invoke(_dropItem.IsChecked == true);

        _cttItem = new MenuItem
        {
            Header = Strings.Get("tray-close-to-tray"),
            IsCheckable = true,
            IsChecked = _cttChecked
        };
        _cttItem.Click += (_, _) => CloseToTrayToggled?.Invoke(_cttItem.IsChecked == true);

        var quit = new MenuItem { Header = Strings.Get("tray-quit") };
        quit.Click += (_, _) => QuitRequested?.Invoke();

        var previous = _menu;
        _menu = new ContextMenu();
        foreach (var item in new Control[] { open, _dropItem, _cttItem, new Separator(), quit })
        {
            _menu.Items.Add(item);
        }
        if (previous is { IsOpen: true }) previous.IsOpen = false;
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
        if (_menu is { IsOpen: true }) _menu.IsOpen = false;
        _menu = null;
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
    private static extern IntPtr CreateIconFromResourceEx(byte[] pbIconBits, uint cbIconBits, bool fIcon, int dwVer);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    // Runtime-drawn icon pixels: dark disc, green down-arrow, grey tray line.
    private static class TrayIconImage
    {
        public static IntPtr CreateHIcon()
        {
            const int size = 32;
            var px = new byte[size * size * 4]; // top-down BGRA
            if (TryLoadEmbeddedIconPixels(px, size))
            {
                return CreateIconFromResourceEx(BuildIcoBytes(px, size), 40 + (uint)(size * size * 4) + 128, true, 0x00030000);
            }

            foreach (var (x0, y0, x1, y1, color, kind) in new (int, int, int, int, (byte, byte, byte), string)[]
            {
                (0, 0, 31, 31, (22, 27, 34), "disc"),
                (15, 6, 16, 20, (63, 185, 80), "vline"),
                (10, 13, 10, 14, (63, 185, 80), "vseg"),
                (22, 13, 22, 14, (63, 185, 80), "vseg"),
                (8, 24, 23, 25, (139, 148, 158), "tline")
            })
            {
                Paint(px, size, x0, y0, x1, y1, color, kind);
            }

            return CreateIconFromResourceEx(BuildIcoBytes(px, size), 40 + (uint)(size * size * 4) + 128, true, 0x00030000);
        }

        private static bool TryLoadEmbeddedIconPixels(byte[] px, int size)
        {
            try
            {
                var info = Application.GetResourceStream(new Uri("pack://application:,,,/app.ico"));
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

        private static byte[] BuildIcoBytes(byte[] topDownBgra, int size)
        {
            var ico = new byte[22 + 40 + size * size * 4 + 128];

            // ICONDIR: reserved(2) type(2) count(2)
            ico[2] = 1;
            ico[4] = 1;

            // Entry: size/res/bitCount/planes handled through the header type.
            ico[6] = (byte)size;
            ico[7] = (byte)size;
            var bytesInRes = 40 + size * size * 4 + 128;
            WriteInt(ico, 14, bytesInRes);
            ico[18] = 22;

            // BITMAPINFOHEADER (height doubled per ICO convention).
            WriteInt(ico, 22 + 0, 40);
            WriteInt(ico, 22 + 4, size);
            WriteInt(ico, 22 + 8, size * 2);
            WriteShort(ico, 22 + 12, 1);
            WriteShort(ico, 22 + 14, 32);

            // XOR pixels: bottom-up.
            for (var row = 0; row < size; row++)
            {
                var srcTopRow = size - 1 - row;
                Buffer.BlockCopy(topDownBgra, srcTopRow * size * 4, ico, 22 + 40 + row * size * 4, size * 4);
            }
            return ico;
        }

        private static void WriteInt(byte[] b, int o, int v)
        {
            b[o] = (byte)(v & 0xFF);
            b[o + 1] = (byte)((v >> 8) & 0xFF);
            b[o + 2] = (byte)((v >> 16) & 0xFF);
            b[o + 3] = (byte)((v >> 24) & 0xFF);
        }

        private static void WriteShort(byte[] b, int o, int v)
        {
            b[o] = (byte)(v & 0xFF);
            b[o + 1] = (byte)((v >> 8) & 0xFF);
        }
    }
}
