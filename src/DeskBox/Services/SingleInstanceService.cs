using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Interop;

namespace DeskBox.Services;

public sealed class SingleInstanceService : IDisposable
{
    private const string MutexName = @"Local\DeskBox.SingleInstance.v1";
    private const string ActivateMessageName = "DeskBox.Activate";
    private const uint HwndBroadcast = 0xFFFF;

    private Mutex? _mutex;
    private HwndSource? _source;
    private Action? _onActivate;
    private int _activateMessage;

    public bool TryAcquire()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        return createdNew;
    }

    /// <summary>第二个实例广播消息，让已运行的实例展开面板。</summary>
    public void NotifyExisting()
    {
        var message = RegisterWindowMessage(ActivateMessageName);
        if (message == 0) return;

        for (var i = 0; i < 3; i++)
        {
            PostMessage(new IntPtr(HwndBroadcast), message, IntPtr.Zero, IntPtr.Zero);
            Thread.Sleep(120);
        }
    }

    public void Attach(Window window, Action onActivate)
    {
        _onActivate = onActivate;
        _activateMessage = RegisterWindowMessage(ActivateMessageName);

        var hwnd = new WindowInteropHelper(window).Handle;
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_activateMessage != 0 && msg == _activateMessage)
        {
            _onActivate?.Invoke();
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
            _source = null;
        }

        _mutex?.Dispose();
        _mutex = null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
}
