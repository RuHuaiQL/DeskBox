using System.Runtime.InteropServices;
using System.Text;
using DeskBox.Interop;

namespace DeskBox.Services.Battery;

/// <summary>找到任务栏与系统托盘区域，提供物理像素锚点、全屏遮挡与 Z-Order 检测。</summary>
public static class BatteryTaskbarLocator
{
    private const uint GaRoot = 2;
    private const uint GwHwndPrev = 3;
    private const uint MonitorDefaultToNearest = 2;

    public sealed record Anchor(
        IntPtr TaskbarHandle,
        WindowPlacement.RECT Taskbar,
        WindowPlacement.RECT NotifyArea,
        WindowPlacement.RECT Monitor,
        bool Visible,
        double Scale);

    public static IntPtr GetTaskbarHandle() => FindWindow("Shell_TrayWnd", null);

    public static Anchor? Find()
    {
        var taskbar = GetTaskbarHandle();
        if (taskbar == IntPtr.Zero || !GetWindowRect(taskbar, out var taskbarRect))
        {
            return null;
        }

        var notify = FindWindowEx(taskbar, IntPtr.Zero, "TrayNotifyWnd", null);
        var notifyRect = taskbarRect;
        if (notify != IntPtr.Zero && GetWindowRect(notify, out var rect))
        {
            notifyRect = rect;
        }
        else
        {
            var scaleGuess = GetDpiForWindow(taskbar) / 96.0;
            var width = (int)Math.Round(340 * (scaleGuess <= 0 ? 1 : scaleGuess));
            notifyRect = new WindowPlacement.RECT
            {
                Left = Math.Max(taskbarRect.Left, taskbarRect.Right - width),
                Top = taskbarRect.Top,
                Right = taskbarRect.Right,
                Bottom = taskbarRect.Bottom,
            };
        }

        var monitor = MonitorFromWindow(taskbar, MonitorDefaultToNearest);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        var monitorRect = GetMonitorInfo(monitor, ref info)
            ? info.rcMonitor
            : taskbarRect;

        // 自动隐藏任务栏滑出屏幕时，GetWindowRect 仍返回窗口矩形，
        // 但它与显示器矩形的交集只有几像素。
        var visibleWidth = Math.Max(0,
            Math.Min(taskbarRect.Right, monitorRect.Right) -
            Math.Max(taskbarRect.Left, monitorRect.Left));
        var visibleHeight = Math.Max(0,
            Math.Min(taskbarRect.Bottom, monitorRect.Bottom) -
            Math.Max(taskbarRect.Top, monitorRect.Top));
        var visible = IsWindowVisible(taskbar) &&
                      visibleWidth >= 8 &&
                      visibleHeight >= 8 &&
                      !IsTaskbarCoveredByFullscreen(monitor, monitorRect);

        var dpi = GetDpiForWindow(taskbar);
        var scale = dpi <= 0 ? 1.0 : dpi / 96.0;

        return new Anchor(taskbar, taskbarRect, notifyRect, monitorRect, visible, scale);
    }

    /// <summary>
    /// 检测前台窗口是否为同一显示器上的真全屏应用（覆盖整块 rcMonitor，区别于普通最大化窗口）。
    /// </summary>
    private static bool IsTaskbarCoveredByFullscreen(IntPtr taskbarMonitor, WindowPlacement.RECT monitorRect)
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            return false;
        }

        var root = GetAncestor(fg, GaRoot);
        if (root != IntPtr.Zero)
        {
            fg = root;
        }

        GetWindowThreadProcessId(fg, out var pid);
        if (pid == (uint)Environment.ProcessId)
        {
            return false;
        }

        if (IsIconic(fg) || !IsWindowVisible(fg))
        {
            return false;
        }

        var className = GetClassNameString(fg);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow")
        {
            return false;
        }

        try
        {
            if (DwmApi.DwmGetWindowAttribute(
                    fg, DwmApi.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 &&
                cloaked != 0)
            {
                return false;
            }
        }
        catch (Exception)
        {
            // 忽略。
        }

        if (MonitorFromWindow(fg, MonitorDefaultToNearest) != taskbarMonitor)
        {
            return false;
        }

        if (!GetWindowRect(fg, out var fgRect))
        {
            return false;
        }

        const int tolerance = 2;
        return fgRect.Left <= monitorRect.Left + tolerance &&
               fgRect.Top <= monitorRect.Top + tolerance &&
               fgRect.Right >= monitorRect.Right - tolerance &&
               fgRect.Bottom >= monitorRect.Bottom - tolerance;
    }

    /// <summary>判断 candidate 窗口在 Z-Order 上是否位于 reference 之上。</summary>
    public static bool IsWindowAbove(IntPtr candidate, IntPtr reference)
    {
        if (candidate == IntPtr.Zero || reference == IntPtr.Zero || candidate == reference)
        {
            return false;
        }

        var cursor = GetWindow(reference, GwHwndPrev);
        var steps = 0;
        while (cursor != IntPtr.Zero && steps < 96)
        {
            if (cursor == candidate)
            {
                return true;
            }

            cursor = GetWindow(cursor, GwHwndPrev);
            steps++;
        }

        return false;
    }

    private static string GetClassNameString(IntPtr hwnd)
    {
        var sb = new StringBuilder(128);
        GetClassName(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public WindowPlacement.RECT rcMonitor;
        public WindowPlacement.RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(
        IntPtr parent, IntPtr childAfter, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out WindowPlacement.RECT rect);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);
}
