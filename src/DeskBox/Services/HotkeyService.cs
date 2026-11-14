using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace DeskBox.Services;

/// <summary>可重新绑定的全局热键（RegisterHotKey），配置持久化到 settings.json。</summary>
public sealed class HotkeyService : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x0D5B;

    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    private const uint ModNoRepeat = 0x4000;
    private const uint AllModifiers = ModAlt | ModControl | ModShift;
    private const int DefaultKey = 0x44; // D
    private const uint DefaultModifiers = ModControl | ModAlt;

    private readonly ConfigService _config;
    private readonly IntPtr _hwnd;
    private readonly HwndSource? _source;
    private readonly Action _onHotkey;
    private bool _registered;

    public bool Enabled { get; private set; }
    public uint Modifiers { get; private set; }
    public int Key { get; private set; }
    public string? LastError { get; private set; }
    public bool IsRegistered => _registered;
    public string Label => Describe(Modifiers, Key);

    public HotkeyService(Window window, ConfigService config, Action onHotkey)
    {
        _config = config;
        _onHotkey = onHotkey;

        _hwnd = new WindowInteropHelper(window).Handle;
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        Enabled = config.Settings.HotkeyEnabled;
        Modifiers = ((uint)config.Settings.HotkeyModifiers) & AllModifiers;
        if (Modifiers == 0)
        {
            Modifiers = DefaultModifiers;
        }

        Key = config.Settings.HotkeyKey is > 0 and < 256
            ? config.Settings.HotkeyKey
            : DefaultKey;

        if (Enabled)
        {
            TryRegister(out var error);
            if (error.Length > 0)
            {
                Debug.WriteLine($"[DeskBox] {error}");
            }
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            _onHotkey();
            handled = true;
        }

        return IntPtr.Zero;
    }

    public bool SetEnabled(bool enabled)
    {
        if (enabled)
        {
            if (!Enabled && !TryRegister(out var error))
            {
                LastError = error;
                return false;
            }

            Enabled = true;
        }
        else
        {
            Unregister();
            Enabled = false;
        }

        LastError = null;
        Save();
        return true;
    }

    /// <summary>尝试使用新的组合键；失败时恢复原热键。</summary>
    public bool TryUpdate(uint modifiers, int key, out string error)
    {
        var normalized = modifiers & AllModifiers;
        if (normalized == 0)
        {
            error = "至少需要 Ctrl / Alt / Shift 之一";
            return false;
        }

        if (key is <= 0 or > 255)
        {
            error = "不支持这个按键";
            return false;
        }

        var oldModifiers = Modifiers;
        var oldKey = Key;
        var wasEnabled = Enabled;
        var wasRegistered = _registered;

        if (!wasEnabled)
        {
            // 关闭状态下只保存，重新启用时再注册。
            Modifiers = normalized;
            Key = key;
            LastError = null;
            Save();
            error = string.Empty;
            return true;
        }

        Unregister();
        Modifiers = normalized;
        Key = key;

        if (TryRegister(out error))
        {
            LastError = null;
            Save();
            return true;
        }

        // 回滚。
        Modifiers = oldModifiers;
        Key = oldKey;
        if (wasRegistered)
        {
            TryRegister(out _);
        }

        LastError = error;
        return false;
    }

    private bool TryRegister(out string error)
    {
        Unregister();

        if (RegisterHotKey(_hwnd, HotkeyId, Modifiers | ModNoRepeat, (uint)Key))
        {
            _registered = true;
            error = string.Empty;
            return true;
        }

        error = $"组合键 {Describe(Modifiers, Key)} 注册失败，可能已被其它程序占用";
        return false;
    }

    private void Unregister()
    {
        if (_registered)
        {
            UnregisterHotKey(_hwnd, HotkeyId);
            _registered = false;
        }
    }

    private void Save()
    {
        _config.Settings.HotkeyEnabled = Enabled;
        _config.Settings.HotkeyModifiers = (int)Modifiers;
        _config.Settings.HotkeyKey = Key;
        _config.SaveLater();
    }

    public static string Describe(uint modifiers, int key)
    {
        var parts = new List<string>(4);
        if ((modifiers & ModControl) != 0) parts.Add("Ctrl");
        if ((modifiers & ModAlt) != 0) parts.Add("Alt");
        if ((modifiers & ModShift) != 0) parts.Add("Shift");

        var name = KeyInterop.KeyFromVirtualKey(key).ToString();
        if (string.IsNullOrWhiteSpace(name))
        {
            name = $"0x{key:X2}";
        }

        parts.Add(name);
        return string.Join("+", parts);
    }

    public void Dispose()
    {
        Unregister();

        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
        }
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
}
