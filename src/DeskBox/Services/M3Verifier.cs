using System.IO;
using System.Text;

namespace DeskBox.Services;

/// <summary>
/// M3 沙箱验证：不触碰真实桌面，使用临时 desktop/data 目录验证
/// 扫描 → 收纳（移动/引用）→ 图标缓存 → 还原 → 回收站删除 → 缺失检测。
/// </summary>
public static class M3Verifier
{
    public static int Run()
    {
        var log = new StringBuilder();
        var failures = 0;
        var logPath = Path.Combine(Path.GetTempPath(), "deskbox-m3.log");
        var root = Path.Combine(Path.GetTempPath(), "DeskBoxM3_" + Guid.NewGuid().ToString("N")[..8]);
        var desktop = Path.Combine(root, "desktop");
        var data = Path.Combine(root, "data");

        void Check(string name, bool ok, string detail = "")
        {
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(string.IsNullOrEmpty(detail) ? "" : "  " + detail)}");
            if (!ok) failures++;
        }

        try
        {
            Directory.CreateDirectory(desktop);
            Directory.CreateDirectory(data);

            var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            var shortcut = Path.Combine(desktop, "记事本.lnk");
            var url = Path.Combine(desktop, "示例网址.url");
            var folder = Path.Combine(desktop, "测试文件夹");
            var exe = Path.Combine(desktop, "便携程序.exe");

            log.AppendLine($"M3 verifier · {DateTime.Now:O}");
            log.AppendLine($"root={root}");
            log.AppendLine();

            Check("创建测试快捷方式", ShortcutService.CreateTestShortcut(
                shortcut, notepad, "--m3", "M3 test"));
            File.WriteAllText(url, "[InternetShortcut]\r\nURL=https://example.com\r\n");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "readme.txt"), "m3");
            File.Copy(notepad, exe, overwrite: true);

            var candidates = DesktopScanner.ScanDirectory(desktop, "测试桌面");
            log.AppendLine($"扫描到 {candidates.Count} 项: " +
                           string.Join(", ", candidates.Select(c => $"{c.Name}[{c.Kind}]")));
            Check("扫描到 4 项", candidates.Count == 4, candidates.Count.ToString());

            var library = new LibraryService(data, desktop);
            var category = library.GetDefaultCategory();
            Check("默认分类存在", category is not null, category?.Name ?? "null");
            if (category is null)
            {
                return Finish(log, logPath, failures, root);
            }

            foreach (var candidate in candidates)
            {
                var outcome = library.Import(candidate, category.Id);
                log.AppendLine($"导入 {candidate.Name}: {(outcome.Success ? "OK" : "FAIL")} {outcome.Message}");
                Check($"导入 {candidate.Name}", outcome.Success, outcome.Message);
            }

            var items = library.AllItems;
            Check("条目数量 = 4", items.Count == 4, items.Count.ToString());

            var shortcutItem = items.FirstOrDefault(i => i.Kind == "shortcut");
            var urlItem = items.FirstOrDefault(i => i.Kind == "url");
            var folderItem = items.FirstOrDefault(i => i.Kind == "folder");
            var exeItem = items.FirstOrDefault(i => i.Kind == "exe");

            Check("快捷方式条目存在", shortcutItem is not null);
            Check("网址条目存在", urlItem is not null);
            Check("文件夹引用存在", folderItem is not null);
            Check("程序引用存在", exeItem is not null);

            if (shortcutItem is not null)
            {
                var stored = library.GetStoredPath(shortcutItem)!;
                Check("快捷方式已移入库", File.Exists(stored), stored);
                Check("原桌面快捷方式已移走", !File.Exists(shortcut));
                Check("库内快捷方式目标可解析",
                    string.Equals(ShortcutService.ResolveTarget(stored), notepad,
                        StringComparison.OrdinalIgnoreCase),
                    ShortcutService.ResolveTarget(stored) ?? "null");
            }

            if (urlItem is not null)
            {
                var stored = library.GetStoredPath(urlItem)!;
                Check("网址文件已移入库", File.Exists(stored));
                Check("网址内容保留",
                    File.ReadAllText(stored).Contains("https://example.com", StringComparison.Ordinal));
            }

            Check("文件夹仍留在原处（引用）", Directory.Exists(folder));
            Check("程序仍留在原处（引用）", File.Exists(exe));
            Check("引用条目无 StoredFile",
                string.IsNullOrEmpty(folderItem?.StoredFile) && string.IsNullOrEmpty(exeItem?.StoredFile));

            var iconCount = items.Count(i => !string.IsNullOrWhiteSpace(i.IconFile));
            Check("至少缓存了 3 个图标", iconCount >= 3, $"count={iconCount}");
            foreach (var item in items.Where(i => !string.IsNullOrWhiteSpace(i.IconFile)))
            {
                var full = Path.Combine(data, item.IconFile!.Replace('/', Path.DirectorySeparatorChar));
                Check($"图标文件存在 {item.DisplayName}", File.Exists(full), item.IconFile!);
            }

            Check("journal 已清理", !File.Exists(Path.Combine(data, "journal.json")));
            Check("library.json 已生成", File.Exists(Path.Combine(data, "library.json")));

            // 还原快捷方式
            if (shortcutItem is not null)
            {
                var restored = library.Restore(shortcutItem, out var detail);
                Check("还原快捷方式", restored && File.Exists(shortcut), detail);
                Check("还原后条目移除", library.AllItems.All(i => i.Id != shortcutItem.Id));
            }

            // 删除网址到回收站
            if (urlItem is not null)
            {
                var stored = library.GetStoredPath(urlItem)!;
                var deleted = library.Delete(urlItem, out var detail);
                Check("网址移入回收站", deleted && !File.Exists(stored), detail);
                Check("删除后条目移除", library.AllItems.All(i => i.Id != urlItem.Id));
            }

            // 引用缺失检测
            if (folderItem is not null)
            {
                Directory.Delete(folder, recursive: true);
                library.RefreshMissingStates();
                var updated = library.AllItems.FirstOrDefault(i => i.Id == folderItem.Id);
                Check("引用缺失被标记", updated?.IsMissing == true);
            }

            // 重新加载库，确认持久化
            var reloaded = new LibraryService(data, desktop);
            Check("重启后条目数量一致", reloaded.AllItems.Count == library.AllItems.Count,
                $"{reloaded.AllItems.Count} vs {library.AllItems.Count}");
            Check("重启后分类存在", reloaded.Categories.Count >= 3);
        }
        catch (Exception ex)
        {
            log.AppendLine("FATAL: " + ex);
            failures++;
        }

        return Finish(log, logPath, failures, root);
    }

    private static int Finish(StringBuilder log, string logPath, int failures, string? root = null)
    {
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

        if (root is not null)
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(logPath, $"cleanup: {ex.Message}{Environment.NewLine}");
                }
                catch (Exception)
                {
                    // 忽略。
                }
            }
        }

        return pass ? 0 : 1;
    }
}
