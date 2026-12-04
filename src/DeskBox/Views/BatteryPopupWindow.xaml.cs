using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using DeskBox.Services;
using DeskBox.Services.Battery;

namespace DeskBox.Views;

/// <summary>
/// 单例复用的外设电量详情弹窗：采用 Show/Hide 生命周期与原生 Deactivated 自动收起，
/// 不再每次点击重复创建窗口、不依赖易失效的全局低级鼠标钩子，彻底杜绝孤立窗口卡死在屏幕左上角。
/// </summary>
public partial class BatteryPopupWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private static readonly IntPtr HwndTopmost = new(-1);

    private readonly Func<Task> _refresh;
    private readonly Action<string> _toggleWired;
    private readonly Action<string> _hideDevice;
    private readonly Action _restoreHidden;

    private int _intervalSeconds = 60;
    private bool _refreshing;
    private bool _allowClose;
    private DateTimeOffset _shownAt;

    public event EventHandler? Hidden;

    public BatteryPopupWindow(
        Func<Task> refresh,
        Action<string> toggleWired,
        Action<string> hideDevice,
        Action restoreHidden)
    {
        _refresh = refresh;
        _toggleWired = toggleWired;
        _hideDevice = hideDevice;
        _restoreHidden = restoreHidden;

        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        Deactivated += OnDeactivated;
        Closing += OnClosing;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style | WsExToolWindow));
    }

    public void SetState(
        IReadOnlyList<PeripheralBattery> devices,
        int intervalSeconds,
        int hiddenCount)
    {
        _intervalSeconds = Math.Max(15, intervalSeconds);
        DeviceList.ItemsSource = devices;
        DeviceList.Visibility = devices.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Visibility = devices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FooterText.Text = $"每 {_intervalSeconds} 秒刷新 · 点击外部或 Esc 关闭";

        if (hiddenCount > 0)
        {
            RestoreHiddenButton.Content = $"恢复隐藏 ({hiddenCount})";
            RestoreHiddenButton.Visibility = Visibility.Visible;
        }
        else
        {
            RestoreHiddenButton.Visibility = Visibility.Collapsed;
        }
    }

    public void ShowAboveRect(WindowPlacement.RECT anchorRect, double dpiScale)
    {
        var scale = dpiScale <= 0 ? 1.0 : dpiScale;
        _shownAt = DateTimeOffset.Now;

        if (!IsVisible)
        {
            Show();
        }

        UpdateLayout();

        var width = (int)Math.Round(Width * scale);
        var height = (int)Math.Round(Math.Max(120, ActualHeight) * scale);
        var gap = (int)Math.Round(8 * scale);

        var pt = new POINT
        {
            X = anchorRect.Left + anchorRect.Width / 2,
            Y = anchorRect.Top + anchorRect.Height / 2,
        };
        var monitor = MonitorFromPoint(pt, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        var bounds = GetMonitorInfo(monitor, ref info)
            ? info.rcMonitor
            : anchorRect;

        var left = anchorRect.Right - width;
        left = Math.Max(bounds.Left + gap, Math.Min(left, bounds.Right - width - gap));
        var top = anchorRect.Top - height - gap;
        if (top < bounds.Top + gap)
        {
            top = Math.Min(bounds.Bottom - height - gap, anchorRect.Bottom + gap);
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            SetWindowPos(hwnd, HwndTopmost, left, top, width, height, 0);
            SetForegroundWindow(hwnd);
        }

        Activate();
    }

    public void HidePopup()
    {
        if (!IsVisible)
        {
            return;
        }

        Hide();
        Hidden?.Invoke(this, EventArgs.Empty);
    }

    public void ForceClose()
    {
        _allowClose = true;
        try { Close(); } catch (Exception) { }
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        // 刚打开的 150ms 内忽略由托盘折叠区收起触发的瞬间失焦。
        if (!IsVisible || DateTimeOffset.Now - _shownAt < TimeSpan.FromMilliseconds(150))
        {
            return;
        }

        HidePopup();
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            HidePopup();
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        RefreshButton.IsEnabled = false;
        var original = RefreshButton.Content;
        RefreshButton.Content = "刷新中…";
        try
        {
            await _refresh();
        }
        catch (Exception)
        {
            // 读取失败时保留现有数据。
        }
        finally
        {
            _refreshing = false;
            if (IsLoaded)
            {
                RefreshButton.Content = original;
                RefreshButton.IsEnabled = true;
            }
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => HidePopup();

    private void ToggleWired_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id } && !string.IsNullOrWhiteSpace(id))
        {
            _toggleWired(id);
        }
    }

    private void HideDevice_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string id } && !string.IsNullOrWhiteSpace(id))
        {
            _hideDevice(id);
        }
    }

    private void RestoreHidden_Click(object sender, RoutedEventArgs e) => _restoreHidden();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            HidePopup();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public WindowPlacement.RECT rcMonitor;
        public WindowPlacement.RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);
}
