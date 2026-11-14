using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using DeskBox.Models;

namespace DeskBox.Services;

/// <summary>
/// v0.3.0 沙箱验证：颜色工具、自定义主题字典、像素图标匹配、
/// 文本/图片引用导入、95% 覆盖率计算。不读取或修改 dist\data。
/// </summary>
public static class M8Verifier
{
    public static int Run()
    {
        var log = new StringBuilder();
        var failures = 0;
        var logPath = Path.Combine(Path.GetTempPath(), "deskbox-m8.log");
        var root = Path.Combine(Path.GetTempPath(), "DeskBoxM8_" + Guid.NewGuid().ToString("N")[..8]);

        void Check(string name, bool ok, string detail = "")
        {
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(string.IsNullOrEmpty(detail) ? "" : "  " + detail)}");
            if (!ok) failures++;
        }

        try
        {
            log.AppendLine($"M8 verifier · {DateTime.Now:O}");
            log.AppendLine($"root={root}");
            log.AppendLine();

            // ---------- ColorUtil ----------
            Check("解析 #RRGGBB",
                ColorUtil.TryParseHex("#2B1B3A", out var color) &&
                color.R == 0x2B && color.G == 0x1B && color.B == 0x3A);
            Check("解析 #RGB",
                ColorUtil.TryParseHex("#abc", out var shortColor) &&
                shortColor.R == 0xAA && shortColor.G == 0xBB && shortColor.B == 0xCC);
            Check("拒绝无 # / 非法编码",
                !ColorUtil.TryParseHex("2B1B3A", out _) &&
                !ColorUtil.TryParseHex("#GGGGGG", out _) &&
                !ColorUtil.TryParseHex("#12345", out _));
            Check("输出 #RRGGBB", ColorUtil.ToHex(color) == "#2B1B3A", ColorUtil.ToHex(color));

            var blended = ColorUtil.Blend(Colors.White, Colors.Black, 0.5);
            Check("颜色混合", Math.Abs(blended.R - 128) <= 1 && Math.Abs(blended.G - 128) <= 1,
                ColorUtil.ToHex(blended));
            Check("对比度 白/黑 ≈ 21",
                Math.Abs(ColorUtil.ContrastRatio(Colors.White, Colors.Black) - 21) < 0.2,
                ColorUtil.ContrastRatio(Colors.White, Colors.Black).ToString("0.0"));

            var hsvOk = true;
            foreach (var sample in new[]
                     {
                         Color.FromRgb(0x0F, 0x6C, 0xBD),
                         Color.FromRgb(0xE5, 0x48, 0x4D),
                         Color.FromRgb(0x12, 0x34, 0x56),
                         Colors.White,
                         Colors.Black,
                     })
            {
                var (h, s, v) = ColorUtil.RgbToHsv(sample);
                var back = ColorUtil.HsvToRgb(h, s, v);
                if (Math.Abs(back.R - sample.R) > 1 ||
                    Math.Abs(back.G - sample.G) > 1 ||
                    Math.Abs(back.B - sample.B) > 1)
                {
                    hsvOk = false;
                    log.AppendLine($"HSV mismatch {ColorUtil.ToHex(sample)} -> {ColorUtil.ToHex(back)}");
                }
            }
            Check("HSV 往返", hsvOk);

            // ---------- 旧设置兼容 ----------
            var oldSettings = JsonSerializer.Deserialize(
                "{\"schemaVersion\":1,\"theme\":\"dark\"}",
                AppJsonContext.Default.AppSettings);
            Check("旧设置反序列化",
                oldSettings is not null &&
                oldSettings.Theme == "dark" &&
                oldSettings.CustomBackground == "#101018" &&
                oldSettings.CustomForeground == "#E8E8F0");

            // ---------- 自定义主题字典 ----------
            var foreground = Color.FromRgb(0xE8, 0xE8, 0xF0);
            var background = Color.FromRgb(0x10, 0x10, 0x18);
            var custom = ThemeService.CreateCustomDictionary(foreground, background);
            var light = new ResourceDictionary
            {
                Source = new Uri(
                    "pack://application:,,,/DeskBox;component/Themes/Light.xaml",
                    UriKind.Absolute),
            };

            var missingKeys = light.Keys.Cast<object>()
                .Select(k => k.ToString() ?? string.Empty)
                .Where(key => !custom.Contains(key))
                .ToList();
            Check("自定义字典包含全部主题键", missingKeys.Count == 0, string.Join(",", missingKeys));

            Check("SolidPanelBrush = 背景",
                custom["SolidPanelBrush"] is SolidColorBrush solid &&
                solid.Color == background);
            Check("TextPrimaryBrush = 前景",
                custom["TextPrimaryBrush"] is SolidColorBrush textBrush &&
                textBrush.Color == foreground);
            Check("自定义球点第二色存在", custom.Contains("BallDotAltBrush"));
            Check("自定义主题对比度足够",
                ColorUtil.ContrastRatio(foreground, background) >= 7,
                ColorUtil.ContrastRatio(foreground, background).ToString("0.0"));

            // ---------- 像素图标匹配 ----------
            static ItemRecord Item(
                string kind,
                string? target = null,
                string? name = null,
                string? original = null,
                string? icon = null)
            {
                return new ItemRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    CategoryId = "c_common",
                    Kind = kind,
                    TargetPath = target,
                    DisplayName = name ?? "测试",
                    OriginalFileName = original ?? "测试.lnk",
                    IconFile = icon,
                };
            }

            Check("匹配计算器",
                AppIconMapService.TryMatch(
                    Item("exe", @"C:\Windows\System32\calc.exe"), out var calc) &&
                calc == PixelIconKind.Calculator);
            Check("匹配资源管理器",
                AppIconMapService.TryMatch(
                    Item("exe", @"C:\Windows\explorer.exe"), out var explorer) &&
                explorer == PixelIconKind.Explorer);
            Check("匹配设置",
                AppIconMapService.TryMatch(
                    Item("exe", @"C:\Windows\ImmersiveControlPanel\SystemSettings.exe"),
                    out var settings) && settings == PixelIconKind.Settings);
            Check("匹配 Edge",
                AppIconMapService.TryMatch(
                    Item("exe", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"),
                    out var edge) && edge == PixelIconKind.Edge);
            Check("匹配终端",
                AppIconMapService.TryMatch(
                    Item("exe", @"C:\Windows\System32\cmd.exe"), out var terminal) &&
                terminal == PixelIconKind.Terminal);
            Check("匹配文本文件",
                AppIconMapService.TryMatch(
                    Item("file", @"C:\Users\Public\Desktop\说明.txt"), out var text) &&
                text == PixelIconKind.Text);
            Check("匹配图片文件",
                AppIconMapService.TryMatch(
                    Item("file", @"C:\Users\Public\Desktop\壁纸.png"), out var image) &&
                image == PixelIconKind.Image);
            Check("匹配回收站名称",
                AppIconMapService.TryMatch(
                    Item("shortcut", null, "回收站"), out var recycle) &&
                recycle == PixelIconKind.RecycleBin);
            Check("http 网址使用 Edge 图标",
                AppIconMapService.TryMatch(
                    Item("url", null, "示例网址"), "https://example.com/", out var url) &&
                url == PixelIconKind.Edge);
            Check("steam 协议不使用 Edge 图标",
                !AppIconMapService.TryMatch(
                    Item("url", null, "OBS Studio"), "steam://rungameid/1905180", out _));
            Check("应用协议不使用 Edge 图标",
                !AppIconMapService.TryMatch(
                    Item("url", null, "第五人格"), "fevergames://mygame/?gameId=73", out _));
            Check("缺少 URL 时不误判",
                !AppIconMapService.TryMatch(Item("url", null, "示例网址"), out _));
            Check("文件夹使用 Explorer 图标",
                AppIconMapService.TryMatch(Item("folder", @"C:\Windows", "Windows"), out var folder) &&
                folder == PixelIconKind.Explorer);
            Check("自定义图标路径被识别",
                AppIconMapService.IsCustomIcon(
                    Item("exe", @"C:\Windows\System32\calc.exe",
                        icon: "cache/icons/custom/demo_1.png")));

            Check("像素图标可加载", AppIconMapService.GetIcon(PixelIconKind.Edge) is not null);

            // ---------- 文本/图片引用导入 ----------
            var data = Path.Combine(root, "data");
            var desktop = Path.Combine(root, "desktop");
            Directory.CreateDirectory(desktop);
            Directory.CreateDirectory(data);

            var textPath = Path.Combine(desktop, "笔记.txt");
            var imagePath = Path.Combine(desktop, "图片.png");
            File.WriteAllText(textPath, "hello");
            File.WriteAllBytes(imagePath, new byte[] { 0x89, 0x50, 0x4E, 0x47 });

            var library = new LibraryService(data, desktop);
            var category = library.GetDefaultCategory()!;
            var textOutcome = library.ImportPath(textPath, category.Id);
            var imageOutcome = library.ImportPath(imagePath, category.Id);
            Check("导入文本引用", textOutcome.Success, textOutcome.Message);
            Check("导入图片引用", imageOutcome.Success, imageOutcome.Message);
            Check("原文件未被移动", File.Exists(textPath) && File.Exists(imagePath));
            Check("文本条目语义",
                textOutcome.Item is { Kind: "file", StoredFile: "" } &&
                textOutcome.Item.TargetPath == textPath);
            Check("图片条目语义",
                imageOutcome.Item is { Kind: "file", StoredFile: "" } &&
                imageOutcome.Item.TargetPath == imagePath);
            Check("文本条目映射文本图标",
                textOutcome.Item is not null &&
                AppIconMapService.TryMatch(textOutcome.Item, out var textKind) &&
                textKind == PixelIconKind.Text);
            Check("图片条目映射图片图标",
                imageOutcome.Item is not null &&
                AppIconMapService.TryMatch(imageOutcome.Item, out var imageKind) &&
                imageKind == PixelIconKind.Image);

            // .url 回归：steam:// 不能被显示成 Edge，http 网页仍然映射 Edge。
            var edgeIcon = AppIconMapService.GetIcon(PixelIconKind.Edge);
            var steamUrl = Path.Combine(desktop, "Steam 游戏.url");
            File.WriteAllText(steamUrl, "[InternetShortcut]\r\nURL=steam://rungameid/993090\r\n");
            var steamOutcome = library.ImportPath(steamUrl, category.Id);
            Check("导入 steam 网址", steamOutcome.Success, steamOutcome.Message);
            if (steamOutcome.Item is { } steamItem)
            {
                var steamIcon = library.GetIcon(steamItem);
                Check("steam 网址不使用 Edge 图标",
                    steamIcon is not null && !ReferenceEquals(steamIcon, edgeIcon));
                Check("steam 网址保留原图标",
                    steamIcon is not null && !AppIconMapService.IsPixelIconImage(steamIcon));
            }

            var webUrl = Path.Combine(desktop, "示例网页.url");
            File.WriteAllText(webUrl, "[InternetShortcut]\r\nURL=https://example.com/\r\n");
            var webOutcome = library.ImportPath(webUrl, category.Id);
            Check("导入 http 网址", webOutcome.Success, webOutcome.Message);
            if (webOutcome.Item is { } webItem)
            {
                Check("http 网址使用 Edge 像素图标",
                    ReferenceEquals(library.GetIcon(webItem), edgeIcon));
            }

            var arbitraryPath = Path.Combine(desktop, "任意.bin");
            File.WriteAllText(arbitraryPath, "x");
            var arbitraryOutcome = library.ImportPath(arbitraryPath, category.Id);
            Check("任意文件作为引用导入",
                arbitraryOutcome.Success &&
                File.Exists(arbitraryPath) &&
                arbitraryOutcome.Item is { Kind: "file", StoredFile: "" });

            // ---------- 95% 覆盖率 ----------
            var work = new WindowPlacement.RECT { Left = 0, Top = 0, Right = 1000, Bottom = 1000 };
            double Coverage(int width) => FullscreenWatcher.ComputeCoverage(
                new WindowPlacement.RECT { Left = 0, Top = 0, Right = width, Bottom = 1000 },
                work);

            Check("94% 不触发", Coverage(940) < 0.95, Coverage(940).ToString("0.000"));
            Check("95% 触发", Coverage(950) >= 0.95, Coverage(950).ToString("0.000"));
            Check("96% 触发", Coverage(960) >= 0.95, Coverage(960).ToString("0.000"));
            Check("越界裁切",
                Math.Abs(FullscreenWatcher.ComputeCoverage(
                    new WindowPlacement.RECT { Left = 500, Top = 0, Right = 1500, Bottom = 1000 },
                    work) - 0.5) < 0.001);
            Check("窗口大于工作区按 100%",
                Math.Abs(FullscreenWatcher.ComputeCoverage(
                    new WindowPlacement.RECT { Left = -100, Top = -100, Right = 1100, Bottom = 1100 },
                    work) - 1.0) < 0.001);
            Check("空工作区返回 0",
                FullscreenWatcher.ComputeCoverage(
                    new WindowPlacement.RECT { Left = 0, Top = 0, Right = 100, Bottom = 100 },
                    new WindowPlacement.RECT { Left = 0, Top = 0, Right = 0, Bottom = 0 }) == 0);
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

        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (Exception)
        {
            // 忽略。
        }

        return pass ? 0 : 1;
    }
}
