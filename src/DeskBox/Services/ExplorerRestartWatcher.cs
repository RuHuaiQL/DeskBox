using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DeskBox.Services;

/// <summary>
/// 监听 Explorer 重启（TaskbarCreated）。重启后桌面视图会重新创建，
/// 需要重新应用“隐藏桌面图标”等状态。事件驱动，无轮询。
/// </summary>
public sealed class ExplorerRestartWatcher : IDisposable
{
    private readonly HwndSource? _source;
    private readonly Action _onRestarted;
    private readonly int _message;

    public ExplorerRestartWatcher(Window window, Action onRestarted)
    {
        _onRestarted = onRestarted;
        _message = RegisterWindowMessage("TaskbarCreated");

        var hwnd = new WindowInteropHelper(window).Handle;
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_message != 0 && msg == _message)
        {
            _onRestarted();
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string lpString);
}
