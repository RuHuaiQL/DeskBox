using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using DeskBox.Interop;

namespace DeskBox.Services;

/// <summary>
/// 事件驱动的前台窗口覆盖检测：不轮询。
/// 前台窗口覆盖当前显示器工作区 ≥95% 时隐藏悬浮球；
/// 同时监听前台切换与前台窗口的尺寸/位置变化，最大化窗口也计入。
/// </summary>
public sealed class FullscreenWatcher : IDisposable
{
    private const uint EventSystemForeground = 0x0003;
    private const uint EventObjectLocationChange = 0x800B;
    private const uint WineventOutOfContext = 0x0000;
    private const uint GaRoot = 2;
    private const uint MonitorDefaultToNearest = 2;
    private const double CoverageThreshold = 0.95;

    private readonly WinEventDelegate _callback;
    private readonly Action<bool> _onChanged;
    private readonly IntPtr _ballHwnd;
    private readonly DispatcherTimer _debounce;
    private readonly IntPtr _foregroundHook;
    private readonly IntPtr _locationHook;
    private bool _last;

    public FullscreenWatcher(Window ball, Action<bool> onChanged)
    {
        _onChanged = onChanged;
        _ballHwnd = new System.Windows.Interop.WindowInteropHelper(ball).Handle;
        _callback = OnWinEvent;

        _debounce = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(180),
        };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Evaluate(GetForegroundWindow());
        };

        _foregroundHook = SetWinEventHook(
            EventSystemForeground,
            EventSystemForeground,
            IntPtr.Zero,
            _callback,
            0,
            0,
            WineventOutOfContext);

        _locationHook = SetWinEventHook(
            EventObjectLocationChange,
            EventObjectLocationChange,
            IntPtr.Zero,
            _callback,
            0,
            0,
            WineventOutOfContext);

        if (_foregroundHook == IntPtr.Zero)
        {
            Debug.WriteLine("[DeskBox] 前台事件钩子失败，全屏检测不可用。");
        }

        Evaluate();
    }

    private void OnWinEvent(
        IntPtr hook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time)
    {
        if (eventType == EventSystemForeground)
        {
            if (hwnd != IntPtr.Zero)
            {
                Evaluate(hwnd);
            }

            return;
        }

        if (eventType != EventObjectLocationChange || idObject != 0)
        {
            return;
        }

        // 只关心当前前台窗口的尺寸/位置变化（F11、游戏切换全屏时不一定有前台事件）。
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return;
        }

        var root = GetAncestor(hwnd, GaRoot);
        if (root != IntPtr.Zero ? root != foreground : hwnd != foreground)
        {
            return;
        }

        // 已经隐藏时不再处理频繁的尺寸事件；恢复由前台事件和 3s 兜底检查负责。
        if (_last)
        {
            return;
        }

        _debounce.Stop();
        _debounce.Start();
    }

    public void Refresh()
    {
        Evaluate(GetForegroundWindow());
    }

    private void Evaluate()
    {
        Evaluate(GetForegroundWindow());
    }

    private void Evaluate(IntPtr hwnd)
    {
        var fullscreen = IsFullscreenWindow(hwnd);
        if (fullscreen == _last)
        {
            return;
        }

        _last = fullscreen;
        _onChanged(fullscreen);
    }

    private bool IsFullscreenWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var root = GetAncestor(hwnd, GaRoot);
        if (root != IntPtr.Zero)
        {
            hwnd = root;
        }

        GetWindowThreadProcessId(hwnd, out var processId);
        if (processId == (uint)Environment.ProcessId)
        {
            return false;
        }

        if (IsIconic(hwnd))
        {
            return false;
        }

        var className = GetWindowClass(hwnd);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        try
        {
            if (DwmApi.DwmGetWindowAttribute(
                    hwnd, DwmApi.DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 &&
                cloaked != 0)
            {
                return false;
            }
        }
        catch (Exception)
        {
            // 忽略，继续用矩形判断。
        }

        if (!GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        if (rect.Width <= 0 || rect.Height <= 0)
        {
            return false;
        }

        // 只隐藏与悬浮球同一显示器上的全屏窗口，另一块屏全屏时球保持可见。
        var ballMonitor = MonitorFromWindow(_ballHwnd, MonitorDefaultToNearest);
        var windowMonitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (ballMonitor != IntPtr.Zero &&
            windowMonitor != IntPtr.Zero &&
            ballMonitor != windowMonitor)
        {
            return false;
        }

        // 以工作区为准：最大化窗口（任务栏可见或自动隐藏）都算占满屏幕。
        var work = WindowPlacement.GetWorkArea(hwnd);
        return ComputeCoverage(rect, work) >= CoverageThreshold;
    }

    /// <summary>窗口矩形与工作区相交面积 / 工作区面积。</summary>
    public static double ComputeCoverage(WindowPlacement.RECT window, WindowPlacement.RECT work)
    {
        if (work.Width <= 0 || work.Height <= 0)
        {
            return 0;
        }

        var left = Math.Max(window.Left, work.Left);
        var top = Math.Max(window.Top, work.Top);
        var right = Math.Min(window.Right, work.Right);
        var bottom = Math.Min(window.Bottom, work.Bottom);
        var width = Math.Max(0, right - left);
        var height = Math.Max(0, bottom - top);

        var workArea = (long)work.Width * work.Height;
        return workArea <= 0 ? 0 : (double)((long)width * height) / workArea;
    }

    private static string GetWindowClass(IntPtr hwnd)
    {
        var buffer = new StringBuilder(256);
        GetClassName(hwnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    public void Dispose()
    {
        _debounce.Stop();

        if (_foregroundHook != IntPtr.Zero)
        {
            UnhookWinEvent(_foregroundHook);
        }

        if (_locationHook != IntPtr.Zero)
        {
            UnhookWinEvent(_locationHook);
        }
    }

    private delegate void WinEventDelegate(
        IntPtr hook, uint eventType, IntPtr hwnd,
        int idObject, int idChild, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax, IntPtr module,
        WinEventDelegate callback, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out WindowPlacement.RECT rect);
}
