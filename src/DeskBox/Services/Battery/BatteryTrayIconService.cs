using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Interop;

namespace DeskBox.Services.Battery;

/// <summary>
/// 原生系统托盘动态电池图标（Shell_NotifyIconW）。
/// 100% 由 Windows 任务栏托管，零闪烁、原生透出磨砂背景，随系统任务栏深浅色自动适配。
/// </summary>
public sealed class BatteryTrayIconService : IDisposable
{
    private const uint NifMessage = 0x0001;
    private const uint NifIcon = 0x0002;
    private const uint NifTip = 0x0004;

    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;

    private const int CallbackMessage = 0x8002;
    private const int WmLButtonUp = 0x0202;
    private const int WmRButtonUp = 0x0205;

    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    // 固定 uID（不使用 NIF_GUID），确保 Windows 11 托盘设置正常记录名称与固定状态。
    private const uint TrayIconId = 202;
    private const string InitialTip = "DeskBox 外设电量";

    private readonly Action _onLeftClick;
    private readonly Action _onRefreshRequested;
    private readonly Action _onDisableRequested;

    private HwndSource? _window;
    private IntPtr _currentIcon;
    private int _taskbarCreated;
    private bool _added;
    private bool _disposed;
    private string _lastTooltip = InitialTip;

    public BatteryTrayIconService(
        Action onLeftClick,
        Action onRefreshRequested,
        Action onDisableRequested)
    {
        _onLeftClick = onLeftClick;
        _onRefreshRequested = onRefreshRequested;
        _onDisableRequested = onDisableRequested;

        _taskbarCreated = RegisterWindowMessage("TaskbarCreated");

        var parameters = new HwndSourceParameters("DeskBoxBatteryTrayHost")
        {
            Width = 0,
            Height = 0,
            WindowStyle = WsPopup,
            ExtendedWindowStyle = WsExToolWindow | WsExNoActivate,
        };
        _window = new HwndSource(parameters);
        _window.AddHook(WndProc);
    }

    public void Update(
        PeripheralBattery? primary,
        string tooltip,
        bool darkTaskbar)
    {
        if (_disposed || _window is null)
        {
            return;
        }

        _lastTooltip = TrimTip(tooltip);

        var scale = BatteryTaskbarLocator.Find()?.Scale ?? 1.0;
        var nextIcon = BatteryTrayIconRenderer.CreateIcon(primary, darkTaskbar, scale);
        if (nextIcon == IntPtr.Zero)
        {
            return;
        }

        var oldIcon = _currentIcon;
        _currentIcon = nextIcon;

        UpsertIcon();

        if (oldIcon != IntPtr.Zero)
        {
            BatteryTrayIconRenderer.DestroyIcon(oldIcon);
        }
    }

    public void OnExplorerRestarted()
    {
        if (_disposed || _window is null)
        {
            return;
        }

        _added = false;
        if (_currentIcon != IntPtr.Zero)
        {
            UpsertIcon();
        }
    }

    /// <summary>
    /// 读取托盘图标的屏幕矩形；若图标在折叠区刚关闭导致返回空矩形 (0,0,0,0) 则返回 false。
    /// </summary>
    public bool TryGetValidIconRect(out WindowPlacement.RECT rect)
    {
        rect = default;
        if (!_added || _window is null)
        {
            return false;
        }

        var identifier = new NOTIFYICONIDENTIFIER
        {
            cbSize = Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            hWnd = _window.Handle,
            uID = TrayIconId,
            guidItem = Guid.Empty,
        };

        if (Shell_NotifyIconGetRect(ref identifier, out rect) != 0)
        {
            return false;
        }

        return rect.Width > 0 &&
               rect.Height > 0 &&
               (rect.Left != 0 || rect.Top != 0);
    }

    public static void OpenSystemTraySettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:taskbar") { UseShellExecute = true });
        }
        catch (Exception)
        {
            // 忽略。
        }
    }

    private void UpsertIcon()
    {
        if (_window is null || _currentIcon == IntPtr.Zero)
        {
            return;
        }

        if (!_added)
        {
            var addData = CreateNotifyData(NifMessage | NifIcon | NifTip, InitialTip);
            if (Shell_NotifyIcon(NimAdd, ref addData))
            {
                _added = true;
                if (!string.Equals(_lastTooltip, InitialTip, StringComparison.Ordinal))
                {
                    var tipData = CreateNotifyData(NifTip, _lastTooltip);
                    Shell_NotifyIcon(NimModify, ref tipData);
                }

                return;
            }
        }

        var modData = CreateNotifyData(NifMessage | NifIcon | NifTip, _lastTooltip);
        if (Shell_NotifyIcon(NimModify, ref modData))
        {
            _added = true;
        }
    }

    private NOTIFYICONDATAW CreateNotifyData(uint flags, string tip)
    {
        return new NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = _window!.Handle,
            uID = TrayIconId,
            uFlags = flags,
            uCallbackMessage = CallbackMessage,
            hIcon = _currentIcon,
            szTip = tip,
            szInfo = string.Empty,
            szInfoTitle = string.Empty,
            guidItem = Guid.Empty,
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == CallbackMessage)
        {
            var mouseMessage = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouseMessage == WmLButtonUp)
            {
                _onLeftClick();
                handled = true;
            }
            else if (mouseMessage == WmRButtonUp)
            {
                ShowContextMenu();
                handled = true;
            }
        }
        else if (_taskbarCreated != 0 && msg == _taskbarCreated)
        {
            OnExplorerRestarted();
        }

        return IntPtr.Zero;
    }

    private void ShowContextMenu()
    {
        try
        {
            var menu = new ContextMenu();

            var refresh = new MenuItem { Header = "立即刷新电量" };
            refresh.Click += (_, _) => _onRefreshRequested();
            menu.Items.Add(refresh);

            var openSettings = new MenuItem { Header = "打开系统托盘图标设置…" };
            openSettings.Click += (_, _) => OpenSystemTraySettings();
            menu.Items.Add(openSettings);

            menu.Items.Add(new Separator());

            var disable = new MenuItem { Header = "关闭外设电量显示" };
            disable.Click += (_, _) => _onDisableRequested();
            menu.Items.Add(disable);

            if (_window is not null)
            {
                SetForegroundWindow(_window.Handle);
            }

            menu.IsOpen = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/Tray] 右键菜单失败: {ex.Message}");
        }
    }

    private static string TrimTip(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return InitialTip;
        }

        var trimmed = text.Trim();
        return trimmed.Length <= 126 ? trimmed : trimmed[..126];
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_added && _window is not null)
        {
            var data = CreateNotifyData(0, string.Empty);
            Shell_NotifyIcon(NimDelete, ref data);
            _added = false;
        }

        if (_window is not null)
        {
            try { _window.RemoveHook(WndProc); } catch (Exception) { }
            try { _window.Dispose(); } catch (Exception) { }
            _window = null;
        }

        if (_currentIcon != IntPtr.Zero)
        {
            BatteryTrayIconRenderer.DestroyIcon(_currentIcon);
            _currentIcon = IntPtr.Zero;
        }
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

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATAW data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int Shell_NotifyIconGetRect(
        ref NOTIFYICONIDENTIFIER identifier, out WindowPlacement.RECT iconLocation);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
