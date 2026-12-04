using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeskBox.Services.Battery;

/// <summary>
/// 监听 Windows 任务栏深浅色与强调色设置（SystemUsesLightTheme / ColorPrevalence），
/// 动态同步外设电量悬浮条、托盘图标与详情弹窗的配色。
/// </summary>
public sealed class TaskbarThemeService : IDisposable
{
    private const int WmSettingChange = 0x001A;
    private const int WmDwmColorizationColorChanged = 0x0320;
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private HwndSource? _listener;
    private ResourceDictionary? _activeDictionary;
    private bool _disposed;

    public bool IsDarkTaskbar { get; private set; }

    public event EventHandler? Changed;

    public void Start()
    {
        if (_disposed)
        {
            return;
        }

        Refresh(force: true);
        EnsureListener();
    }

    public void Refresh(bool force = false)
    {
        if (_disposed)
        {
            return;
        }

        var dark = DetectIsDarkTaskbar();
        if (!force && dark == IsDarkTaskbar && _activeDictionary is not null)
        {
            return;
        }

        IsDarkTaskbar = dark;
        ApplyPalette(dark);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static bool DetectIsDarkTaskbar()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var systemLight = key?.GetValue("SystemUsesLightTheme") is int lightVal && lightVal != 0;
            var colorPrevalence = key?.GetValue("ColorPrevalence") is int accentVal && accentVal != 0;

            if (colorPrevalence && TryGetAccentColor(out var accent))
            {
                return ColorUtil.RelativeLuminance(accent) < 0.45;
            }

            return !systemLight;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/Theme] 读取任务栏主题失败: {ex.Message}");
            return false;
        }
    }

    private static bool TryGetAccentColor(out Color color)
    {
        color = default;
        try
        {
            if (DwmGetColorizationColor(out var argb, out _) == 0)
            {
                color = Color.FromRgb(
                    (byte)((argb >> 16) & 0xFF),
                    (byte)((argb >> 8) & 0xFF),
                    (byte)(argb & 0xFF));
                return true;
            }
        }
        catch (Exception)
        {
            // 忽略，尝试注册表兜底。
        }

        try
        {
            using var dwm = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (dwm?.GetValue("AccentColor") is int abgr)
            {
                color = Color.FromRgb(
                    (byte)(abgr & 0xFF),
                    (byte)((abgr >> 8) & 0xFF),
                    (byte)((abgr >> 16) & 0xFF));
                return true;
            }
        }
        catch (Exception)
        {
            // 忽略。
        }

        return false;
    }

    private void ApplyPalette(bool dark)
    {
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var next = CreateDictionary(dark);
        var merged = app.Resources.MergedDictionaries;
        if (_activeDictionary is not null)
        {
            var idx = merged.IndexOf(_activeDictionary);
            merged.Remove(_activeDictionary);
            if (idx >= 0 && idx <= merged.Count)
            {
                merged.Insert(idx, next);
            }
            else
            {
                merged.Add(next);
            }
        }
        else
        {
            merged.Add(next);
        }

        _activeDictionary = next;
    }

    private static ResourceDictionary CreateDictionary(bool dark)
    {
        var dict = new ResourceDictionary();

        void Add(string key, string hex)
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            dict[key] = brush;
        }

        if (dark)
        {
            Add("BatterySurfaceBrush", "#202020");
            Add("BatterySurfaceAltBrush", "#242424");
            Add("BatteryBorderBrush", "#3D3D3D");
            Add("BatteryDividerBrush", "#363636");
            Add("BatteryTextPrimaryBrush", "#F5F5F5");
            Add("BatteryTextSecondaryBrush", "#C5C5C5");
            Add("BatteryTextTertiaryBrush", "#9A9A9A");
            Add("BatteryAccentBrush", "#60CDFF");
            Add("BatteryDangerBrush", "#FF6B6B");
            Add("BatteryFieldBrush", "#2F2F2F");
            Add("BatteryFieldBorderBrush", "#484848");
            Add("BatteryBarHoverBrush", "#1CFFFFFF");
            Add("BatteryBarPressedBrush", "#2BFFFFFF");
            Add("BatteryChipBackgroundBrush", "#333333");
            Add("BatteryChipActiveBrush", "#60CDFF");
            Add("BatteryChipActiveTextBrush", "#141414");
        }
        else
        {
            Add("BatterySurfaceBrush", "#F9F9F9");
            Add("BatterySurfaceAltBrush", "#F9F9F9");
            Add("BatteryBorderBrush", "#DCDCDC");
            Add("BatteryDividerBrush", "#E5E5E5");
            Add("BatteryTextPrimaryBrush", "#1A1A1A");
            Add("BatteryTextSecondaryBrush", "#525252");
            Add("BatteryTextTertiaryBrush", "#6B6B6B");
            Add("BatteryAccentBrush", "#005FB8");
            Add("BatteryDangerBrush", "#C42B1C");
            Add("BatteryFieldBrush", "#FFFFFF");
            Add("BatteryFieldBorderBrush", "#D0D0D0");
            Add("BatteryBarHoverBrush", "#66FFFFFF");
            Add("BatteryBarPressedBrush", "#99FFFFFF");
            Add("BatteryChipBackgroundBrush", "#EBEBEB");
            Add("BatteryChipActiveBrush", "#005FB8");
            Add("BatteryChipActiveTextBrush", "#FFFFFF");
        }

        return dict;
    }

    private void EnsureListener()
    {
        if (_listener is not null)
        {
            return;
        }

        try
        {
            // 必须是顶层未显示窗口（而非 HWND_MESSAGE），才能接收到广播的
            // WM_SETTINGCHANGE 与 WM_DWMCOLORIZATIONCOLORCHANGED。
            var parameters = new HwndSourceParameters("DeskBoxTaskbarThemeListener")
            {
                Width = 0,
                Height = 0,
                WindowStyle = WsPopup,
                ExtendedWindowStyle = WsExToolWindow | WsExNoActivate,
            };
            _listener = new HwndSource(parameters);
            _listener.AddHook(WndProc);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/Theme] 主题监听窗口创建失败: {ex.Message}");
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmDwmColorizationColorChanged)
        {
            Refresh();
        }
        else if (msg == WmSettingChange && wParam == IntPtr.Zero && lParam != IntPtr.Zero)
        {
            var area = Marshal.PtrToStringUni(lParam);
            if (string.Equals(area, "ImmersiveColorSet", StringComparison.Ordinal) ||
                string.Equals(area, "WindowsThemeElement", StringComparison.Ordinal))
            {
                Refresh();
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_listener is not null)
        {
            try { _listener.RemoveHook(WndProc); } catch (Exception) { }
            try { _listener.Dispose(); } catch (Exception) { }
            _listener = null;
        }

        if (_activeDictionary is not null && Application.Current is not null)
        {
            try { Application.Current.Resources.MergedDictionaries.Remove(_activeDictionary); }
            catch (Exception) { }
            _activeDictionary = null;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetColorizationColor(out uint pcrColorization, out bool pfOpaqueBlend);
}
