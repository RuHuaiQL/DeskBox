using System.Windows;
using System.Windows.Interop;
using DeskBox.Interop;

namespace DeskBox.Services;

public enum BackdropKind
{
    Acrylic,
    Mica,
    LegacyAcrylic,
    Solid,
}

public readonly record struct BackdropResult(
    BackdropKind Kind,
    string Detail,
    int ExtendHr,
    int AcrylicHr,
    int MicaHr);

/// <summary>
/// 像素主题使用不透明纯色面板：方角、关闭系统模糊、关闭圆角窗口。
/// 保留 BackdropResult 结构以兼容现有调用方。
/// </summary>
public static class WindowBackdrop
{
    public static BackdropResult Apply(Window window, bool dark)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return new BackdropResult(BackdropKind.Solid, "窗口句柄未创建", 0, 0, 0);
        }

        var square = DwmApi.DWMWCP_DONOTROUND;
        DwmApi.DwmSetWindowAttribute(
            hwnd, DwmApi.DWMWA_WINDOW_CORNER_PREFERENCE, ref square, sizeof(int));

        var noBackdrop = DwmApi.DWMSBT_NONE;
        DwmApi.DwmSetWindowAttribute(
            hwnd, DwmApi.DWMWA_SYSTEMBACKDROP_TYPE, ref noBackdrop, sizeof(int));

        var noBorder = unchecked((int)DwmApi.DWMWA_COLOR_NONE);
        DwmApi.DwmSetWindowAttribute(
            hwnd, DwmApi.DWMWA_BORDER_COLOR, ref noBorder, sizeof(int));

        var darkMode = dark ? 1 : 0;
        DwmApi.DwmSetWindowAttribute(
            hwnd, DwmApi.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkMode, sizeof(int));

        // 清除之前可能启用的 DWM 帧扩展/模糊。
        var margins = new DwmApi.MARGINS { Left = 0, Right = 0, Top = 0, Bottom = 0 };
        var extendHr = DwmApi.DwmExtendFrameIntoClientArea(hwnd, ref margins);

        return new BackdropResult(
            BackdropKind.Solid, "像素纯色面板", extendHr, 0, 0);
    }
}
