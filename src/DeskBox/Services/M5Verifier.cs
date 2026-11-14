using System.IO;
using System.Text;
using System.Text.Json;
using DeskBox.Models;

namespace DeskBox.Services;

/// <summary>M5 数据/系统层验证：热键标签、设置序列化、桌面图标状态读取。</summary>
public static class M5Verifier
{
    public static int Run()
    {
        var log = new StringBuilder();
        var failures = 0;
        var logPath = Path.Combine(Path.GetTempPath(), "deskbox-m5.log");

        void Check(string name, bool ok, string detail = "")
        {
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(string.IsNullOrEmpty(detail) ? "" : "  " + detail)}");
            if (!ok) failures++;
        }

        try
        {
            log.AppendLine($"M5 verifier · {DateTime.Now:O}");
            log.AppendLine();

            Check("热键标签 Ctrl+Alt+D",
                HotkeyService.Describe(3, 0x44) == "Ctrl+Alt+D",
                HotkeyService.Describe(3, 0x44));
            Check("热键标签 Ctrl+Shift+F9",
                HotkeyService.Describe(6, 0x78) == "Ctrl+Shift+F9",
                HotkeyService.Describe(6, 0x78));
            Check("热键标签 Shift+Space",
                HotkeyService.Describe(4, 0x20) == "Shift+Space",
                HotkeyService.Describe(4, 0x20));

            var settings = new AppSettings
            {
                Theme = "dark",
                AutoStart = true,
                HotkeyEnabled = false,
                HotkeyModifiers = 6,
                HotkeyKey = 0x78,
                DesktopIconsHidden = true,
            };

            var json = JsonSerializer.Serialize(settings, AppJsonContext.Default.AppSettings);
            var roundTrip = JsonSerializer.Deserialize(json, AppJsonContext.Default.AppSettings);
            Check("设置包含热键字段", json.Contains("\"hotkeyModifiers\"", StringComparison.Ordinal) &&
                                      json.Contains("\"hotkeyKey\"", StringComparison.Ordinal) &&
                                      json.Contains("\"desktopIconsHidden\"", StringComparison.Ordinal));
            Check("设置往返一致",
                roundTrip is not null &&
                roundTrip.HotkeyEnabled == false &&
                roundTrip.HotkeyModifiers == 6 &&
                roundTrip.HotkeyKey == 0x78 &&
                roundTrip.DesktopIconsHidden,
                json.Replace(Environment.NewLine, " "));

            var visible = DesktopIconService.TryGetVisible(out var detail);
            Check("桌面图标状态可读取", visible.HasValue, detail);
            if (visible.HasValue)
            {
                log.AppendLine($"当前桌面图标：{(visible.Value ? "显示" : "隐藏")}");
            }
        }
        catch (Exception ex)
        {
            log.AppendLine("FATAL: " + ex);
            failures++;
        }

        var pass = failures == 0;
        log.AppendLine();
        log.AppendLine($"RESULT: {(pass ? "PASS" : "FAIL")} · failures={failures}");

        try
        {
            File.WriteAllText(logPath, log.ToString());
        }
        catch (Exception)
        {
            // 忽略。
        }

        return pass ? 0 : 1;
    }
}
