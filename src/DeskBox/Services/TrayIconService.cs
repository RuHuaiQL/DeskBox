using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DeskBox.Services;

/// <summary>Shell_NotifyIcon 托盘图标（不引入 WinForms）。</summary>
public sealed class TrayIconService : IDisposable
{
    private const uint NifMessage = 0x0001;
    private const uint NifIcon = 0x0002;
    private const uint NifTip = 0x0004;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;

    private const int CallbackMessage = 0x8001;
    private const int WmLButtonUp = 0x0202;
    private const int WmLButtonDblClk = 0x0203;
    private const int WmRButtonUp = 0x0205;
    private const uint IdiApplication = 32512;

    private readonly IntPtr _hwnd;
    private readonly HwndSource? _source;
    private readonly Action _onLeftClick;
    private readonly Action _onRightClick;
    private readonly IntPtr _hIcon;
    private readonly bool _ownsIcon;
    private readonly int _taskbarCreated;
    private bool _added;

    public TrayIconService(Window window, Action onLeftClick, Action onRightClick)
    {
        _onLeftClick = onLeftClick;
        _onRightClick = onRightClick;
        _hwnd = new WindowInteropHelper(window).Handle;

        _hIcon = LoadAppIcon(out _ownsIcon);
        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        AddIcon();
    }

    private void AddIcon()
    {
        if (_hIcon == IntPtr.Zero)
        {
            return;
        }

        var data = new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NifMessage | NifIcon | NifTip,
            uCallbackMessage = CallbackMessage,
            hIcon = _hIcon,
            szTip = "DeskBox 桌面盒",
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
            guidItem = Guid.Empty,
        };

        if (Shell_NotifyIcon(NimAdd, ref data))
        {
            _added = true;
            return;
        }

        if (Shell_NotifyIcon(NimModify, ref data))
        {
            _added = true;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            var mouseMessage = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMessage is WmLButtonUp or WmLButtonDblClk)
            {
                _onLeftClick();
            }
            else if (mouseMessage == WmRButtonUp)
            {
                _onRightClick();
            }

            handled = true;
        }
        else if (_taskbarCreated != 0 && msg == _taskbarCreated)
        {
            _added = false;
            AddIcon();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = new NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
                hWnd = _hwnd,
                uID = 1,
                szTip = string.Empty,
                szInfo = string.Empty,
                szInfoTitle = string.Empty,
            };
            Shell_NotifyIcon(NimDelete, ref data);
            _added = false;
        }

        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
        }

        if (_ownsIcon && _hIcon != IntPtr.Zero)
        {
            DestroyIcon(_hIcon);
        }
    }

    private static IntPtr LoadAppIcon(out bool ownsIcon)
    {
        ownsIcon = false;
        try
        {
            var path = Environment.ProcessPath
                       ?? Process.GetCurrentProcess().MainModule?.FileName;
            if (!string.IsNullOrEmpty(path))
            {
                ExtractIconEx(path, 0, out var large, out var small, 1);
                var icon = small != IntPtr.Zero ? small : large;
                if (small != IntPtr.Zero && large != IntPtr.Zero)
                {
                    DestroyIcon(large);
                }

                if (icon != IntPtr.Zero)
                {
                    ownsIcon = true;
                    return icon;
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DeskBox] 提取托盘图标失败: {ex.Message}");
        }

        return LoadIcon(IntPtr.Zero, new IntPtr(IdiApplication));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uTimeoutOrVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATAW data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(
        string file, int index, out IntPtr largeIcon, out IntPtr smallIcon, uint count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr iconName);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
