using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskBox.Models;

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>system | light | dark | custom</summary>
    public string Theme { get; set; } = "system";

    /// <summary>自定义主题的前景/背景色，#RRGGBB。</summary>
    public string CustomForeground { get; set; } = "#E8E8F0";

    public string CustomBackground { get; set; } = "#101018";

    /// <summary>悬浮球停靠的屏幕边缘：right / left / top / bottom。</summary>
    public string BallEdge { get; set; } = "right";

    /// <summary>悬浮球沿停靠边缘的位置（0..1）；left/right 为纵向，top/bottom 为横向。</summary>
    public double BallTopRatio { get; set; } = 0.46;

    public bool AutoStart { get; set; }

    public bool HideBallInFullscreen { get; set; } = true;

    public bool FirstRunCompleted { get; set; }

    /// <summary>是否已补加过「系统工具」分类；用户删除后不再自动重建。</summary>
    public bool SystemToolsSeeded { get; set; }

    /// <summary>是否在任务栏托盘区显示外设电量图标。</summary>
    public bool PeripheralBatteryEnabled { get; set; }

    /// <summary>用户手动隐藏的外设 ID 列表。</summary>
    public List<string> PeripheralBatteryHiddenIds { get; set; } = new();

    /// <summary>用户手动标记为有线/无电量的外设 ID 覆盖列表。</summary>
    public List<string> PeripheralBatteryWiredIds { get; set; } = new();

    /// <summary>任务栏最多直接显示的设备数（1–2，兼容旧配置）。</summary>
    public int PeripheralBatteryMaxTaskbarItems { get; set; } = 2;

    /// <summary>后台采集间隔（秒）。</summary>
    public int PeripheralBatteryPollIntervalSeconds { get; set; } = 60;

    /// <summary>全局热键是否启用。</summary>
    public bool HotkeyEnabled { get; set; } = true;

    /// <summary>Win32 修饰键位：Alt=1，Ctrl=2，Shift=4。</summary>
    public int HotkeyModifiers { get; set; } = 3;

    /// <summary>Win32 虚拟键码，默认 D。</summary>
    public int HotkeyKey { get; set; } = 0x44;

    /// <summary>DeskBox 最后一次设置的桌面图标状态（true=隐藏），用于 Explorer 重启后恢复。</summary>
    public bool DesktopIconsHidden { get; set; }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(LibraryDocument))]
[JsonSerializable(typeof(JournalEntry))]
public partial class AppJsonContext : JsonSerializerContext
{
}
