using System.IO;
using System.Text;
using System.Text.Json;
using DeskBox.Models;

namespace DeskBox.Services;

/// <summary>
/// v0.4.0 沙箱验证：任意文件/文件夹引用导入、引用型快捷方式/网址、
/// 系统工具分类一次性播种、6 个新像素图标。不读取或修改 dist\data。
/// </summary>
public static class M9Verifier
{
    public static int Run()
    {
        var log = new StringBuilder();
        var failures = 0;
        var logPath = Path.Combine(Path.GetTempPath(), "deskbox-m9.log");
        var root = Path.Combine(Path.GetTempPath(), "DeskBoxM9_" + Guid.NewGuid().ToString("N")[..8]);

        void Check(string name, bool ok, string detail = "")
        {
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(string.IsNullOrEmpty(detail) ? "" : "  " + detail)}");
            if (!ok)
            {
                failures++;
            }
        }

        try
        {
            log.AppendLine($"M9 verifier · {DateTime.Now:O}");
            log.AppendLine($"root={root}");
            log.AppendLine();

            // ---------- 系统工具目录 ----------
            var tools = SystemToolCatalog.Resolve();
            Check("系统工具目录解析",
                tools.Count >= 8 && tools.All(t => File.Exists(t.TargetPath)),
                $"{tools.Count} 项：" + string.Join("、", tools.Select(t => t.DisplayName)));
            Check("系统工具名称齐全",
                new[] { "任务管理器", "控制面板", "设置", "终端", "计算器", "文件资源管理器",
                        "服务", "设备管理器", "磁盘管理", "截图工具" }
                    .All(name => tools.Any(t => t.DisplayName == name)));

            // ---------- 系统工具播种 ----------
            var data = Path.Combine(root, "data");
            var desktop = Path.Combine(root, "desktop");
            Directory.CreateDirectory(desktop);
            var library = new LibraryService(data, desktop);
            var category = library.GetDefaultCategory()!;
            var beforeCategories = library.Categories.Count;
            var beforeItems = library.AllItems.Count;

            var seeded = library.SeedSystemTools(tools);
            var systemCategory = library.Categories.FirstOrDefault(c =>
                c.Id == SystemToolCatalog.CategoryId);
            var systemItems = systemCategory is null
                ? new List<ItemRecord>()
                : library.GetItems(systemCategory.Id).ToList();

            Check("系统工具分类已创建", seeded.CategoryCreated && systemCategory is not null);
            Check("系统工具分类名为系统工具", systemCategory?.Name == "系统工具");
            Check("系统工具追加在末尾",
                systemCategory is not null &&
                library.Categories.Last().Id == systemCategory.Id);
            Check("系统工具条目数量", systemItems.Count == tools.Count,
                $"{systemItems.Count}/{tools.Count}");
            Check("系统工具条目均为引用",
                systemItems.All(i => i.Kind is "exe" or "file" &&
                                     i.StoredFile.Length == 0 &&
                                     i.TargetPath is not null &&
                                     File.Exists(i.TargetPath)),
                $"categories {beforeCategories}->{library.Categories.Count}, " +
                $"items {beforeItems}->{library.AllItems.Count}");

            var again = library.SeedSystemTools(tools);
            Check("系统工具重复播种不重复",
                !again.CategoryCreated &&
                again.ItemsAdded == 0 &&
                library.GetItems(systemCategory!.Id).Count == tools.Count);

            // 已有同名用户分类时不注入
            var collisionData = Path.Combine(root, "collision");
            var collision = new LibraryService(collisionData, desktop);
            var userCategory = collision.CreateCategory("系统工具", out _)!;
            var collisionSeed = collision.SeedSystemTools(tools);
            Check("同名用户分类不注入",
                !collisionSeed.CategoryCreated &&
                collisionSeed.ItemsAdded == 0 &&
                collision.GetItems(userCategory.Id).Count == 0);

            // 删除分类后，App 的 settings 标记应阻止重建。
            var gateData = Path.Combine(root, "gate");
            var gate = new LibraryService(gateData, desktop);
            gate.SeedSystemTools(tools);
            var gateCategory = gate.Categories.First(c => c.Id == SystemToolCatalog.CategoryId);
            gate.DeleteCategory(gateCategory.Id, out _);
            var gateSettings = JsonSerializer.Deserialize(
                "{\"schemaVersion\":1,\"systemToolsSeeded\":true}",
                AppJsonContext.Default.AppSettings)!;
            if (!gateSettings.SystemToolsSeeded)
            {
                gate.SeedSystemTools(tools);
            }

            Check("删除后不自动重建",
                gate.Categories.All(c => c.Id != SystemToolCatalog.CategoryId));

            // ---------- 任意文件引用 ----------
            var files = new Dictionary<string, string>();
            foreach (var extension in new[] { ".pdf", ".bin", ".zip", ".bat", ".docx" })
            {
                var path = Path.Combine(desktop, "任意文件" + extension);
                File.WriteAllText(path, "deskbox");
                files[extension] = path;
            }

            var imported = new Dictionary<string, ImportOutcome>();
            foreach (var pair in files)
            {
                imported[pair.Key] = library.ImportReference(pair.Value, category.Id);
            }

            Check("任意文件全部导入成功",
                imported.Values.All(o => o.Success), string.Join("; ",
                    imported.Where(p => !p.Value.Success).Select(p => p.Key + ":" + p.Value.Message)));
            Check("任意文件语义为引用",
                imported.Values.All(o =>
                    o.Item is { Kind: "file", StoredFile: "" } &&
                    o.Item.TargetPath == o.Item.OriginalDesktopPath));
            Check("任意文件未被移动",
                files.Values.All(File.Exists));
            Check("任意文件可启动",
                imported[".pdf"].Item is { } pdfItem &&
                library.GetLaunchPath(pdfItem) == files[".pdf"]);
            Check("任意文件可显示图标",
                library.GetIcon(imported[".docx"].Item!) is not null);

            var duplicate = library.ImportReference(files[".pdf"], category.Id);
            Check("重复路径被拒绝", !duplicate.Success && duplicate.Message == "已经在收纳库中");
            var duplicateCase = library.ImportReference(
                Path.Combine(desktop, "任意文件.PDF"), category.Id);
            Check("大小写不同仍判重", !duplicateCase.Success);

            var folderPath = Path.Combine(desktop, "任意文件夹");
            Directory.CreateDirectory(folderPath);
            var folderOutcome = library.ImportReference(folderPath, category.Id);
            Check("任意文件夹引用",
                folderOutcome.Success &&
                folderOutcome.Item is { Kind: "folder", StoredFile: "" } &&
                Directory.Exists(folderPath));

            File.Delete(files[".bin"]);
            library.RefreshMissingStates();
            Check("目标删除后标记缺失", imported[".bin"].Item!.IsMissing);

            // ---------- .lnk / .url 引用 ----------
            var notepad = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "System32", "notepad.exe");
            var linkPath = Path.Combine(desktop, "引用快捷方式.lnk");
            Check("创建测试快捷方式",
                ShortcutService.CreateTestShortcut(linkPath, notepad, "", "M9"));
            var linkOutcome = library.ImportReference(linkPath, category.Id);
            Check("快捷方式只引用",
                linkOutcome.Success &&
                linkOutcome.Item is { Kind: "shortcut", StoredFile: "" } &&
                linkOutcome.Item.TargetPath == linkPath &&
                File.Exists(linkPath));
            Check("引用快捷方式启动原文件",
                linkOutcome.Item is { } linkItem &&
                library.GetLaunchPath(linkItem) == linkPath);

            var movedLink = Path.Combine(desktop, "移动快捷方式.lnk");
            Check("创建移动测试快捷方式",
                ShortcutService.CreateTestShortcut(movedLink, notepad, "", "M9"));
            var movedOutcome = library.Import(
                new DesktopCandidate(movedLink, "移动快捷方式", "shortcut", "快捷方式", "桌面", false),
                category.Id);
            Check("桌面导入默认仍移动快捷方式",
                movedOutcome.Success &&
                movedOutcome.Item is { } movedItem &&
                movedItem.StoredFile.Length > 0 &&
                !File.Exists(movedLink));

            var edgeIcon = AppIconMapService.GetIcon(PixelIconKind.Edge);
            var httpUrl = Path.Combine(desktop, "网页.url");
            File.WriteAllText(httpUrl,
                "[InternetShortcut]\r\nURL=https://example.com/\r\n");
            var httpOutcome = library.ImportReference(httpUrl, category.Id);
            Check("引用网址保留原文件",
                httpOutcome.Success && File.Exists(httpUrl) &&
                httpOutcome.Item is { Kind: "url", StoredFile: "" } &&
                httpOutcome.Item.TargetPath == httpUrl);
            Check("引用 http 网址显示 Edge 图标",
                httpOutcome.Item is { } httpItem &&
                ReferenceEquals(library.GetIcon(httpItem), edgeIcon));

            var steamUrl = Path.Combine(desktop, "Steam 游戏.url");
            File.WriteAllText(steamUrl,
                "[InternetShortcut]\r\nURL=steam://rungameid/993090\r\n");
            var steamOutcome = library.ImportReference(steamUrl, category.Id);
            Check("引用 steam 网址不使用 Edge 图标",
                steamOutcome.Item is { } steamItem &&
                !ReferenceEquals(library.GetIcon(steamItem), edgeIcon));

            // ---------- 新像素图标映射 ----------
            static ItemRecord Item(string kind, string? target, string? name = null)
            {
                return new ItemRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    CategoryId = "c_common",
                    Kind = kind,
                    TargetPath = target,
                    DisplayName = name ?? "测试",
                    OriginalFileName = "测试",
                };
            }

            Check("匹配任务管理器",
                AppIconMapService.TryMatch(
                    Item("exe", @"C:\Windows\System32\taskmgr.exe"), out var taskmgr) &&
                taskmgr == PixelIconKind.TaskManager);
            Check("匹配控制面板",
                AppIconMapService.TryMatch(
                    Item("exe", @"C:\Windows\System32\control.exe"), out var control) &&
                control == PixelIconKind.ControlPanel);
            Check("匹配服务",
                AppIconMapService.TryMatch(
                    Item("file", @"C:\Windows\System32\services.msc"), out var services) &&
                services == PixelIconKind.Services);
            Check("匹配设备管理器",
                AppIconMapService.TryMatch(
                    Item("file", @"C:\Windows\System32\devmgmt.msc"), out var devmgmt) &&
                devmgmt == PixelIconKind.DeviceManager);
            Check("匹配磁盘管理",
                AppIconMapService.TryMatch(
                    Item("file", @"C:\Windows\System32\diskmgmt.msc"), out var diskmgmt) &&
                diskmgmt == PixelIconKind.DiskManagement);
            Check("匹配截图工具",
                AppIconMapService.TryMatch(
                    Item("exe", @"C:\Windows\System32\SnippingTool.exe"), out var snip) &&
                snip == PixelIconKind.SnippingTool);
            Check("名称匹配任务管理器",
                AppIconMapService.TryMatch(
                    Item("shortcut", null, "任务管理器"), out var taskmgrName) &&
                taskmgrName == PixelIconKind.TaskManager);
            Check("名称匹配服务（精确）",
                AppIconMapService.TryMatch(
                    Item("shortcut", null, "服务"), out var serviceName) &&
                serviceName == PixelIconKind.Services);
            Check("服务器不误判为服务",
                !AppIconMapService.TryMatch(Item("shortcut", null, "服务器"), out _));

            var newKinds = new[]
            {
                PixelIconKind.TaskManager, PixelIconKind.ControlPanel,
                PixelIconKind.Services, PixelIconKind.DeviceManager,
                PixelIconKind.DiskManagement, PixelIconKind.SnippingTool,
            };
            Check("6 个新图标可加载",
                newKinds.All(kind =>
                {
                    var image = AppIconMapService.GetIcon(kind);
                    return image.PixelWidth == 128 && image.PixelHeight == 128;
                }));

            // ---------- 品牌默认图标 ----------
            Check("QQ 品牌图标",
                AppIconMapService.TryMatchBrand(
                    Item("exe", @"D:\QQNT\QQ.exe", "QQ"), out var qqBrand) &&
                qqBrand == BrandIconKind.Qq);
            Check("哔哩哔哩品牌图标",
                AppIconMapService.TryMatchBrand(
                    Item("exe", @"D:\Bilibili\bilibili\哔哩哔哩.exe", "Bilibili"),
                    out var biliBrand) &&
                biliBrand == BrandIconKind.Bilibili);
            Check("微信品牌图标",
                AppIconMapService.TryMatchBrand(
                    Item("exe", @"D:\WeChat\WeChat.exe", "微信"), out var wxBrand) &&
                wxBrand == BrandIconKind.WeChat);
            Check("抖音品牌图标",
                AppIconMapService.TryMatchBrand(
                    Item("exe", @"D:\Douyin\douyin.exe", "抖音"), out var dyBrand) &&
                dyBrand == BrandIconKind.Douyin);
            Check("网易云音乐品牌图标",
                AppIconMapService.TryMatchBrand(
                    Item("exe", @"D:\网易云音乐\cloudmusic.exe", "网易云音乐"),
                    out var musicBrand) &&
                musicBrand == BrandIconKind.CloudMusic);
            Check("引用快捷方式按名称识别品牌",
                AppIconMapService.TryMatchBrand(
                    Item("shortcut", @"C:\Users\Public\Desktop\微信.lnk", "微信"),
                    out var wxName) &&
                wxName == BrandIconKind.WeChat);
            Check("企业微信不使用微信图标",
                !AppIconMapService.TryMatchBrand(
                    Item("exe", @"D:\WXWork\WXWork.exe", "企业微信"), out _));
            Check("QQ音乐不使用QQ图标",
                !AppIconMapService.TryMatchBrand(
                    Item("exe", @"D:\QQMusic\QQMusic.exe", "QQ音乐"), out _));

            var brandKinds = new[]
            {
                BrandIconKind.Qq, BrandIconKind.Bilibili, BrandIconKind.WeChat,
                BrandIconKind.Douyin, BrandIconKind.CloudMusic,
            };
            Check("5 个品牌图标可加载且使用平滑缩放",
                brandKinds.All(kind =>
                {
                    var image = AppIconMapService.GetBrandIcon(kind);
                    return image.PixelWidth == 128 &&
                           image.PixelHeight == 128 &&
                           !AppIconMapService.IsPixelIconImage(image);
                }));

            var qqExe = Path.Combine(desktop, "QQ.exe");
            File.WriteAllText(qqExe, "x");
            var qqOutcome = library.ImportReference(qqExe, category.Id);
            Check("条目显示品牌默认图标",
                qqOutcome.Item is { } qqItem &&
                ReferenceEquals(
                    library.GetIcon(qqItem),
                    AppIconMapService.GetBrandIcon(BrandIconKind.Qq)));

            // ---------- 设置兼容 ----------
            var oldSettings = JsonSerializer.Deserialize(
                "{\"schemaVersion\":1,\"theme\":\"dark\"}",
                AppJsonContext.Default.AppSettings);
            Check("旧设置无系统工具标记",
                oldSettings is not null && !oldSettings.SystemToolsSeeded);
            var seededSettings = JsonSerializer.Deserialize(
                "{\"schemaVersion\":1,\"systemToolsSeeded\":true}",
                AppJsonContext.Default.AppSettings);
            Check("系统工具标记可读取",
                seededSettings is not null && seededSettings.SystemToolsSeeded);

            // ---------- 默认分类顺序未被播种污染 ----------
            var freshData = Path.Combine(root, "fresh");
            var fresh = new LibraryService(freshData, desktop);
            Check("未调用播种时仍为默认三分类",
                fresh.Categories.Select(c => c.Name)
                    .SequenceEqual(new[] { "常用", "工具", "游戏" }));
        }
        catch (Exception ex)
        {
            log.AppendLine("EXCEPTION " + ex);
            failures++;
        }
        finally
        {
            try
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
            catch (Exception)
            {
                // 忽略清理失败。
            }

            log.AppendLine();
            log.AppendLine($"RESULT: {(failures == 0 ? "PASS" : "FAIL")} · failures={failures}");
            File.WriteAllText(logPath, log.ToString());
        }

        return failures == 0 ? 0 : 1;
    }
}
