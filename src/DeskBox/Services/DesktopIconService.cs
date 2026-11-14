using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using DeskBox.Interop;
using ComIServiceProvider = DeskBox.Interop.IServiceProvider;

namespace DeskBox.Services;

/// <summary>
/// 幂等地隐藏/显示桌面图标（等价于桌面右键 → 查看 → 显示桌面图标）。
/// 先用 IFolderView2 查询真实状态，再发送系统菜单命令切换，最后复核。
/// </summary>
public static class DesktopIconService
{
    private const string AdvancedKeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    public static bool? TryGetVisible(out string detail)
    {
        var flags = GetFolderFlags(out var comDetail);
        if (flags.HasValue)
        {
            detail = comDetail;
            return (flags.Value & ShellCom.FWF_NOICONS) == 0;
        }

        var registry = ReadHideIconsRegistry();
        if (registry.HasValue)
        {
            detail = $"{comDetail}; 回退注册表 HideIcons={registry.Value}";
            return registry.Value == 0;
        }

        detail = $"{comDetail}; 无法读取状态";
        return null;
    }

    public static bool SetVisible(bool visible, out string detail)
    {
        var before = TryGetVisible(out var beforeDetail);

        if (!before.HasValue)
        {
            // 不盲目切换：状态未知时宁可失败。
            detail = $"无法确定当前状态，已取消操作。{beforeDetail}";
            return false;
        }

        if (before.Value == visible)
        {
            detail = $"状态已是{(visible ? "显示" : "隐藏")}，无需操作。{beforeDetail}";
            return true;
        }

        var commandError = "未找到 SHELLDLL_DefView";
        var defView = FindDesktopDefView();
        if (defView != IntPtr.Zero)
        {
            SendMessage(
                defView,
                ShellCom.WM_COMMAND,
                new IntPtr(ShellCom.ToggleDesktopIconsCommand),
                IntPtr.Zero);

            if (WaitForState(visible, 1200, out var afterCommand))
            {
                detail = $"WM_COMMAND 0x7402 切换成功。{afterCommand}";
                return true;
            }

            commandError = afterCommand;
        }

        if (TrySetFolderFlags(visible, out var flagsDetail))
        {
            if (WaitForState(visible, 800, out var afterFlags))
            {
                detail = $"IFolderView2 设置成功。{flagsDetail} {afterFlags}";
                return true;
            }

            detail =
                $"WM_COMMAND 后状态未变化（{commandError}）；" +
                $"IFolderView2 已调用但未生效（{flagsDetail}）";
            return false;
        }

        detail =
            $"WM_COMMAND 后状态未变化（{commandError}）；" +
            $"IFolderView2 设置失败（{flagsDetail}）";
        return false;
    }

    private static bool WaitForState(bool visible, int timeoutMs, out string detail)
    {
        var start = Environment.TickCount64;
        detail = string.Empty;

        while (Environment.TickCount64 - start < timeoutMs)
        {
            var state = TryGetVisible(out detail);
            if (state == visible)
            {
                return true;
            }

            Thread.Sleep(100);
        }

        return false;
    }

    private static uint? GetFolderFlags(out string detail)
    {
        IFolderView2? folderView = null;
        try
        {
            folderView = GetDesktopFolderView(out detail);
            if (folderView is null)
            {
                return null;
            }

            var hr = folderView.GetCurrentFolderFlags(out var flags);
            if (hr < 0)
            {
                detail = $"GetCurrentFolderFlags 失败 0x{hr:X8}";
                return null;
            }

            detail = $"IFolderView2 flags=0x{flags:X8}";
            return flags;
        }
        catch (Exception ex)
        {
            detail = $"{ex.GetType().Name}: {ex.Message}";
            return null;
        }
        finally
        {
            Release(folderView);
        }
    }

    private static bool TrySetFolderFlags(bool visible, out string detail)
    {
        IFolderView2? folderView = null;
        try
        {
            folderView = GetDesktopFolderView(out detail);
            if (folderView is null)
            {
                return false;
            }

            var hr = folderView.GetCurrentFolderFlags(out var flags);
            if (hr < 0)
            {
                detail = $"GetCurrentFolderFlags 失败 0x{hr:X8}";
                return false;
            }

            var mask = ShellCom.FWF_NOICONS;
            var value = visible ? 0u : ShellCom.FWF_NOICONS;
            hr = folderView.SetCurrentFolderFlags(mask, value);
            if (hr < 0)
            {
                detail = $"SetCurrentFolderFlags 失败 0x{hr:X8}";
                return false;
            }

            detail = $"SetCurrentFolderFlags(mask=0x{mask:X}, value=0x{value:X}) 成功";
            return true;
        }
        catch (Exception ex)
        {
            detail = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
        finally
        {
            Release(folderView);
        }
    }

    private static IFolderView2? GetDesktopFolderView(out string detail)
    {
        object? shellWindowsObject = null;
        object? desktopObject = null;
        object? browserObject = null;

        try
        {
            var type = Type.GetTypeFromCLSID(ShellCom.ClsidShellWindows, throwOnError: true)!;
            shellWindowsObject = Activator.CreateInstance(type)!;

            // IShellWindows 是 dual interface，不同系统上的 DispId 不稳定；
            // 用 IDispatch 按名称调用更稳妥（与 PowerShell 的 late binding 一致）。
            var args = new object?[]
            {
                null,
                null,
                ShellCom.SWC_DESKTOP,
                0,
                ShellCom.SWFO_NEEDDISPATCH,
            };

            desktopObject = shellWindowsObject.GetType().InvokeMember(
                "FindWindowSW",
                System.Reflection.BindingFlags.InvokeMethod,
                binder: null,
                target: shellWindowsObject,
                args: args);

            var hwnd = args[3] is int h ? h : 0;
            detail = $"FindWindowSW(hwnd={hwnd})";

            if (desktopObject is not ComIServiceProvider provider)
            {
                detail += "；桌面对象不支持 IServiceProvider";
                return null;
            }

            var service = ShellCom.SID_STopLevelBrowser;
            var iid = typeof(IShellBrowser).GUID;
            var hr = provider.QueryService(ref service, ref iid, out var browserPtr);
            if (hr < 0 || browserPtr == IntPtr.Zero)
            {
                detail = $"QueryService 失败 0x{hr:X8}";
                return null;
            }

            try
            {
                browserObject = Marshal.GetObjectForIUnknown(browserPtr);
                var browser = (IShellBrowser)browserObject;
                hr = browser.QueryActiveShellView(out var viewPtr);
                if (hr < 0 || viewPtr == IntPtr.Zero)
                {
                    detail = $"QueryActiveShellView 失败 0x{hr:X8}";
                    return null;
                }

                try
                {
                    var viewObject = Marshal.GetObjectForIUnknown(viewPtr);
                    if (viewObject is IFolderView2 folderView)
                    {
                        detail = "IFolderView2 获取成功";
                        return folderView;
                    }

                    detail = "IShellView 不支持 IFolderView2";
                    Release(viewObject);
                    return null;
                }
                finally
                {
                    Marshal.Release(viewPtr);
                }
            }
            finally
            {
                Marshal.Release(browserPtr);
            }
        }
        catch (Exception ex)
        {
            detail = $"{ex.GetType().Name}: {ex.Message}";
            return null;
        }
        finally
        {
            Release(browserObject);
            Release(desktopObject);
            Release(shellWindowsObject);
        }
    }

    private static IntPtr FindDesktopDefView()
    {
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero)
        {
            var direct = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (direct != IntPtr.Zero)
            {
                return direct;
            }
        }

        var found = IntPtr.Zero;
        EnumWindows((hwnd, _) =>
        {
            var child = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (child == IntPtr.Zero)
            {
                return true;
            }

            found = child;
            return false;
        }, IntPtr.Zero);

        return found;
    }

    private static int? ReadHideIconsRegistry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AdvancedKeyPath);
            return key?.GetValue("HideIcons") switch
            {
                int i => i,
                long l => (int)l,
                _ => null,
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            try
            {
                Marshal.FinalReleaseComObject(comObject);
            }
            catch (Exception)
            {
                // 忽略释放阶段的异常。
            }
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(
        IntPtr parent, IntPtr childAfter, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(
        IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
}
