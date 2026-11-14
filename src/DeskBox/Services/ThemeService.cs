using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeskBox.Services;

public enum ThemeMode
{
    System,
    Light,
    Dark,
    Custom,
}

public sealed class ThemeService
{
    private const int WM_SETTINGCHANGE = 0x001A;

    private static readonly Color DefaultCustomForeground = Color.FromRgb(0xE8, 0xE8, 0xF0);
    private static readonly Color DefaultCustomBackground = Color.FromRgb(0x10, 0x10, 0x18);

    private readonly ConfigService _config;
    private ResourceDictionary? _currentDictionary;

    public ThemeMode Mode { get; private set; }
    public bool IsDark { get; private set; }

    public event EventHandler? Changed;

    public string Label => Mode switch
    {
        ThemeMode.Light => "浅色",
        ThemeMode.Dark => "深色",
        ThemeMode.Custom => "自定义",
        _ => "跟随系统",
    };

    public Color CustomForeground =>
        ColorUtil.TryParseHex(_config.Settings.CustomForeground, out var foreground)
            ? foreground
            : DefaultCustomForeground;

    public Color CustomBackground =>
        ColorUtil.TryParseHex(_config.Settings.CustomBackground, out var background)
            ? background
            : DefaultCustomBackground;

    public ThemeService(ConfigService config)
    {
        _config = config;
        Mode = Enum.TryParse<ThemeMode>(config.Settings.Theme, ignoreCase: true, out var mode)
            ? mode
            : ThemeMode.System;
    }

    public void Initialize()
    {
        IsDark = ResolveIsDark();
        _currentDictionary = CreateDictionary(IsDark);
        Application.Current.Resources.MergedDictionaries.Insert(0, _currentDictionary);
    }

    public void SetMode(ThemeMode mode)
    {
        Mode = mode;
        _config.Settings.Theme = mode.ToString().ToLowerInvariant();
        _config.SaveLater();
        Apply(force: true);
    }

    public void SetCustomColors(Color foreground, Color background)
    {
        _config.Settings.CustomForeground = ColorUtil.ToHex(foreground);
        _config.Settings.CustomBackground = ColorUtil.ToHex(background);
        _config.Settings.Theme = "custom";
        Mode = ThemeMode.Custom;
        _config.SaveLater();
        Apply(force: true);
    }

    public void CycleMode()
    {
        SetMode(Mode switch
        {
            ThemeMode.System => ThemeMode.Light,
            ThemeMode.Light => ThemeMode.Dark,
            ThemeMode.Dark => ThemeMode.System,
            _ => ThemeMode.System,
        });
    }

    /// <summary>系统主题变化时调用；仅在“跟随系统”模式下重新应用。</summary>
    public void RefreshFromSystem()
    {
        if (Mode == ThemeMode.System)
        {
            Apply(force: false);
        }
    }

    public void Attach(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        var source = HwndSource.FromHwnd(hwnd);
        source?.AddHook(WndProc);
    }

    private void Apply(bool force)
    {
        var dark = ResolveIsDark();
        if (!force && dark == IsDark)
        {
            return;
        }

        IsDark = dark;

        var newDictionary = CreateDictionary(dark);
        var merged = Application.Current.Resources.MergedDictionaries;

        if (_currentDictionary is not null)
        {
            var index = merged.IndexOf(_currentDictionary);
            merged.Remove(_currentDictionary);
            if (index < 0 || index > merged.Count) index = 0;
            merged.Insert(index, newDictionary);
        }
        else
        {
            merged.Insert(0, newDictionary);
        }

        _currentDictionary = newDictionary;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private bool ResolveIsDark()
    {
        return Mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.Light => false,
            ThemeMode.Custom => ColorUtil.RelativeLuminance(CustomBackground) < 0.5,
            _ => IsSystemDark(),
        };
    }

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private ResourceDictionary CreateDictionary(bool dark)
    {
        if (Mode == ThemeMode.Custom)
        {
            return CreateCustomDictionary(CustomForeground, CustomBackground);
        }

        var uri = new Uri(
            $"pack://application:,,,/DeskBox;component/Themes/{(dark ? "Dark" : "Light")}.xaml",
            UriKind.Absolute);
        return new ResourceDictionary { Source = uri };
    }

    public static ResourceDictionary CreateCustomDictionary(Color foreground, Color background)
    {
        var dictionary = new ResourceDictionary();

        void Add(string key, Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            dictionary[key] = brush;
        }

        var accentText = ColorUtil.ContrastText(foreground);
        var danger = Color.FromRgb(0xE5, 0x48, 0x4D);

        Add("PanelTintBrush", background);
        Add("SolidPanelBrush", background);
        Add("PanelBorderBrush", foreground);

        Add("TextPrimaryBrush", foreground);
        Add("TextSecondaryBrush", ColorUtil.Blend(foreground, background, 0.72));
        Add("TextTertiaryBrush", ColorUtil.Blend(foreground, background, 0.52));

        Add("AccentBrush", foreground);
        Add("AccentTextBrush", accentText);
        Add("AccentSoftBrush", ColorUtil.Blend(foreground, background, 0.18));
        Add("AccentBorderBrush", ColorUtil.Blend(foreground, background, 0.55));
        Add("HoverBrush", ColorUtil.Blend(foreground, background, 0.10));
        Add("SelectedBrush", ColorUtil.Blend(foreground, background, 0.22));
        Add("DividerBrush", ColorUtil.Blend(foreground, background, 0.18));

        Add("FieldBrush", ColorUtil.Blend(foreground, background, 0.06));
        Add("FieldFocusBrush", ColorUtil.Blend(foreground, background, 0.10));
        Add("FieldBorderBrush", ColorUtil.Blend(foreground, background, 0.16));

        Add("MenuBackgroundBrush", ColorUtil.Shade(background, IsLight(background) ? 0.97 : 1.10));
        Add("MenuBorderBrush", ColorUtil.Blend(foreground, background, 0.35));
        Add("ScrollThumbBrush", ColorUtil.Blend(foreground, background, 0.55));

        Add("BallBackgroundBrush", background);
        Add("BallBorderBrush", foreground);
        Add("BallDotBrush", foreground);
        Add("BallDotAltBrush", ColorUtil.Blend(foreground, background, 0.62));

        Add("DangerBrush", danger);
        Add("DangerTextBrush", ColorUtil.ContrastText(danger));
        Add("ScrimBrush", Color.FromArgb(0x66, 0, 0, 0));

        return dictionary;
    }

    private static bool IsLight(Color color) => ColorUtil.RelativeLuminance(color) >= 0.5;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_SETTINGCHANGE && wParam == IntPtr.Zero && lParam != IntPtr.Zero)
        {
            var name = Marshal.PtrToStringUni(lParam);
            if (string.Equals(name, "ImmersiveColorSet", StringComparison.Ordinal))
            {
                RefreshFromSystem();
            }
        }

        return IntPtr.Zero;
    }
}
