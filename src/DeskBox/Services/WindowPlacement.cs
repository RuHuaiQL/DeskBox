using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DeskBox.Services;

/// <summary>
/// 全部使用物理像素定位，避免 PerMonitorV2 下 WPF Left/Top 的 DPI 换算偏差。
/// 悬浮球可停靠在工作区四条边，水平/垂直贴边，不额外留白。
/// </summary>
public static class WindowPlacement
{
    public const double BallSizeDip = 46;
    public const double PanelWidthDip = 400;
    public const double PanelHeightDip = 520;

    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Right - Left;
        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    public static string NormalizeEdge(string? edge)
    {
        return edge switch
        {
            "left" => "left",
            "top" => "top",
            "bottom" => "bottom",
            _ => "right",
        };
    }

    /// <summary>把球贴到指定边缘。ratio 是沿边缘的归一化位置。</summary>
    public static void PlaceBall(Window window, string? edge, double ratio)
    {
        var hwnd = Handle(window);
        if (hwnd == IntPtr.Zero) return;

        var work = GetWorkArea(hwnd);
        var scale = GetScale(hwnd);
        var size = (int)Math.Round(BallSizeDip * scale);
        var dock = NormalizeEdge(edge);
        var position = Math.Clamp(ratio, 0, 1);

        int left;
        int top;

        switch (dock)
        {
            case "left":
                left = work.Left;
                top = work.Top + (int)Math.Round(position * Math.Max(0, work.Height - size));
                break;
            case "top":
                top = work.Top;
                left = work.Left + (int)Math.Round(position * Math.Max(0, work.Width - size));
                break;
            case "bottom":
                top = work.Bottom - size;
                left = work.Left + (int)Math.Round(position * Math.Max(0, work.Width - size));
                break;
            default:
                left = work.Right - size;
                top = work.Top + (int)Math.Round(position * Math.Max(0, work.Height - size));
                break;
        }

        SetWindowPos(hwnd, IntPtr.Zero, left, top, size, size, SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>拖动过程中自由移动，限制在当前显示器工作区内。</summary>
    public static void SetBallPosition(Window ball, int left, int top)
    {
        var hwnd = Handle(ball);
        if (hwnd == IntPtr.Zero) return;

        GetWindowRect(hwnd, out var rect);
        var work = GetWorkArea(hwnd);
        var clampedLeft = Math.Clamp(
            left, work.Left, Math.Max(work.Left, work.Right - rect.Width));
        var clampedTop = Math.Clamp(
            top, work.Top, Math.Max(work.Top, work.Bottom - rect.Height));

        SetWindowPos(
            hwnd,
            IntPtr.Zero,
            clampedLeft,
            clampedTop,
            rect.Width,
            rect.Height,
            SwpNoZOrder | SwpNoActivate);
    }

    /// <summary>松手后吸附到最近的边缘，并返回新的停靠信息。</summary>
    public static (string Edge, double Ratio) SnapBall(Window ball)
    {
        var hwnd = Handle(ball);
        if (hwnd == IntPtr.Zero)
        {
            return ("right", 0.46);
        }

        GetWindowRect(hwnd, out var rect);
        var work = GetWorkArea(hwnd);
        var centerX = rect.Left + rect.Width / 2.0;
        var centerY = rect.Top + rect.Height / 2.0;

        var leftDistance = centerX - work.Left;
        var rightDistance = work.Right - centerX;
        var topDistance = centerY - work.Top;
        var bottomDistance = work.Bottom - centerY;

        var edge = "right";
        var nearest = rightDistance;

        if (leftDistance < nearest)
        {
            nearest = leftDistance;
            edge = "left";
        }

        if (topDistance < nearest)
        {
            nearest = topDistance;
            edge = "top";
        }

        if (bottomDistance < nearest)
        {
            edge = "bottom";
        }

        double ratio;
        if (edge is "left" or "right")
        {
            var available = Math.Max(1, work.Height - rect.Height);
            ratio = (rect.Top - work.Top) / (double)available;
        }
        else
        {
            var available = Math.Max(1, work.Width - rect.Width);
            ratio = (rect.Left - work.Left) / (double)available;
        }

        ratio = Math.Clamp(ratio, 0, 1);
        PlaceBall(ball, edge, ratio);
        return (edge, ratio);
    }

    public static void PlacePanel(Window panel, Window ball, string? edge)
    {
        // 面板可能尚未 Show()，先确保 HWND 存在，才能在显示前完成定位。
        var panelHwnd = new WindowInteropHelper(panel).EnsureHandle();
        var ballHwnd = Handle(ball);
        if (panelHwnd == IntPtr.Zero || ballHwnd == IntPtr.Zero) return;

        GetWindowRect(ballHwnd, out var ballRect);
        var work = GetWorkArea(ballHwnd);
        var scale = GetScale(ballHwnd);
        var margin = (int)Math.Round(8 * scale);
        var gap = (int)Math.Round(10 * scale);
        var dock = NormalizeEdge(edge);

        var panelWidth = (int)Math.Round(PanelWidthDip * scale);
        var panelHeight = (int)Math.Round(PanelHeightDip * scale);

        // 工作区太小时收窄，避免完全超出屏幕。
        panelWidth = Math.Min(panelWidth, Math.Max(280, work.Width - margin * 2));
        panelHeight = Math.Min(panelHeight, Math.Max(320, work.Height - margin * 2));

        // 让 WPF 的布局尺寸与物理尺寸保持一致，避免被 Width/Height 重新撑回去。
        panel.Width = panelWidth / scale;
        panel.Height = panelHeight / scale;

        int left;
        int top;

        if (dock is "left" or "right")
        {
            left = dock == "right"
                ? ballRect.Left - gap - panelWidth
                : ballRect.Right + gap;

            if (left < work.Left + margin || left + panelWidth > work.Right - margin)
            {
                var flipped = dock == "right"
                    ? ballRect.Right + gap
                    : ballRect.Left - gap - panelWidth;
                if (flipped >= work.Left + margin &&
                    flipped + panelWidth <= work.Right - margin)
                {
                    left = flipped;
                }
            }

            left = Math.Clamp(
                left,
                work.Left + margin,
                Math.Max(work.Left + margin, work.Right - panelWidth - margin));

            top = ballRect.Top + ballRect.Height / 2 - panelHeight / 2;
            top = Math.Clamp(
                top,
                work.Top + margin,
                Math.Max(work.Top + margin, work.Bottom - panelHeight - margin));
        }
        else
        {
            top = dock == "top"
                ? ballRect.Bottom + gap
                : ballRect.Top - gap - panelHeight;

            if (top < work.Top + margin || top + panelHeight > work.Bottom - margin)
            {
                var flipped = dock == "top"
                    ? ballRect.Top - gap - panelHeight
                    : ballRect.Bottom + gap;
                if (flipped >= work.Top + margin &&
                    flipped + panelHeight <= work.Bottom - margin)
                {
                    top = flipped;
                }
            }

            top = Math.Clamp(
                top,
                work.Top + margin,
                Math.Max(work.Top + margin, work.Bottom - panelHeight - margin));

            left = ballRect.Left + ballRect.Width / 2 - panelWidth / 2;
            left = Math.Clamp(
                left,
                work.Left + margin,
                Math.Max(work.Left + margin, work.Right - panelWidth - margin));
        }

        SetWindowPos(panelHwnd, IntPtr.Zero, left, top, panelWidth, panelHeight, SwpNoZOrder | SwpNoActivate);
    }

    public static RECT GetWindowBounds(Window window)
    {
        GetWindowRect(Handle(window), out var rect);
        return rect;
    }

    public static RECT GetWorkArea(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfo(monitor, ref info) ? info.rcWork : info.rcMonitor;
    }

    public static RECT GetMonitorBounds(IntPtr hwnd)
    {
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        return GetMonitorInfo(monitor, ref info) ? info.rcMonitor : info.rcWork;
    }

    public static IntPtr GetMonitorHandle(IntPtr hwnd)
        => MonitorFromWindow(hwnd, MonitorDefaultToNearest);

    public static double GetScale(Window window) => GetScale(Handle(window));

    public static double GetScale(IntPtr hwnd)
    {
        var dpi = GetDpiForWindow(hwnd);
        return dpi <= 0 ? 1.0 : dpi / 96.0;
    }

    public static POINT GetCursorPosition()
    {
        GetCursorPos(out var point);
        return point;
    }

    private static IntPtr Handle(Window window)
        => new WindowInteropHelper(window).Handle;

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);
}
