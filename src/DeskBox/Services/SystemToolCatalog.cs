using System.IO;

namespace DeskBox.Services;

public sealed record SystemToolDefinition(
    string Id,
    string DisplayName,
    string Kind,
    string TargetPath);

/// <summary>
/// 「系统工具」分类的默认条目。只返回本机真实存在的目标，
/// 避免在精简系统/不同 Windows 版本上出现丢失条目。
/// </summary>
public static class SystemToolCatalog
{
    public const string CategoryId = "c_system_tools";
    public const string CategoryName = "系统工具";

    public static IReadOnlyList<SystemToolDefinition> Resolve()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        if (string.IsNullOrWhiteSpace(windows))
        {
            return Array.Empty<SystemToolDefinition>();
        }

        var system32 = Path.Combine(windows, "System32");
        var appAliases = Path.Combine(local, "Microsoft", "WindowsApps");

        var entries = new (string Id, string Name, string Kind, string[] Candidates)[]
        {
            ("sys_taskmgr", "任务管理器", "exe",
                new[] { Path.Combine(system32, "taskmgr.exe") }),
            ("sys_controlpanel", "控制面板", "exe",
                new[] { Path.Combine(system32, "control.exe") }),
            ("sys_settings", "设置", "exe",
                new[] { Path.Combine(windows, "ImmersiveControlPanel", "SystemSettings.exe") }),
            ("sys_terminal", "终端", "exe",
                new[]
                {
                    Path.Combine(appAliases, "wt.exe"),
                    Path.Combine(system32, "wt.exe"),
                    Path.Combine(system32, "WindowsPowerShell", "v1.0", "powershell.exe"),
                    Path.Combine(system32, "cmd.exe"),
                }),
            ("sys_calculator", "计算器", "exe",
                new[] { Path.Combine(system32, "calc.exe") }),
            ("sys_explorer", "文件资源管理器", "exe",
                new[] { Path.Combine(windows, "explorer.exe") }),
            ("sys_services", "服务", "file",
                new[] { Path.Combine(system32, "services.msc") }),
            ("sys_devicemanager", "设备管理器", "file",
                new[] { Path.Combine(system32, "devmgmt.msc") }),
            ("sys_diskmanagement", "磁盘管理", "file",
                new[] { Path.Combine(system32, "diskmgmt.msc") }),
            ("sys_snippingtool", "截图工具", "exe",
                new[]
                {
                    Path.Combine(appAliases, "SnippingTool.exe"),
                    Path.Combine(system32, "SnippingTool.exe"),
                }),
        };

        var tools = new List<SystemToolDefinition>(entries.Length);
        foreach (var entry in entries)
        {
            var target = entry.Candidates.FirstOrDefault(File.Exists);
            if (target is not null)
            {
                tools.Add(new SystemToolDefinition(entry.Id, entry.Name, entry.Kind, target));
            }
        }

        return tools;
    }
}
