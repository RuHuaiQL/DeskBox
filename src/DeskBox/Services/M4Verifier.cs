using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskBox.Models;

namespace DeskBox.Services;

/// <summary>
/// M4 沙箱验证：分类增删改、条目重命名、跨分类移动、排序、自定义图标、
/// 拖入导入以及移动中断后的日志恢复。全部使用临时目录。
/// </summary>
public static class M4Verifier
{
    public static int Run()
    {
        var log = new StringBuilder();
        var failures = 0;
        var logPath = Path.Combine(Path.GetTempPath(), "deskbox-m4.log");
        var root = Path.Combine(Path.GetTempPath(), "DeskBoxM4_" + Guid.NewGuid().ToString("N")[..8]);
        var desktop = Path.Combine(root, "desktop");
        var staging = Path.Combine(root, "staging");
        var data = Path.Combine(root, "data");

        void Check(string name, bool ok, string detail = "")
        {
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(string.IsNullOrEmpty(detail) ? "" : "  " + detail)}");
            if (!ok) failures++;
        }

        try
        {
            Directory.CreateDirectory(desktop);
            Directory.CreateDirectory(staging);
            Directory.CreateDirectory(data);

            var notepad = Path.Combine(Environment.SystemDirectory, "notepad.exe");
            var shortcutA = Path.Combine(desktop, "记事本 A.lnk");
            var shortcutB = Path.Combine(desktop, "记事本 B.lnk");
            var url = Path.Combine(desktop, "示例网址.url");
            var folder = Path.Combine(desktop, "测试文件夹");

            log.AppendLine($"M4 verifier · {DateTime.Now:O}");
            log.AppendLine($"root={root}");
            log.AppendLine();

            ShortcutService.CreateTestShortcut(shortcutA, notepad, "--m4-a", "M4");
            ShortcutService.CreateTestShortcut(shortcutB, notepad, "--m4-b", "M4");
            File.WriteAllText(url, "[InternetShortcut]\r\nURL=https://example.com\r\n");
            Directory.CreateDirectory(folder);

            var library = new LibraryService(data, desktop);
            var common = library.GetDefaultCategory()!;
            foreach (var candidate in DesktopScanner.ScanDirectory(desktop, "测试"))
            {
                var outcome = library.Import(candidate, common.Id);
                Check($"导入 {candidate.Name}", outcome.Success, outcome.Message);
            }

            Check("导入 4 项", library.AllItems.Count == 4, library.AllItems.Count.ToString());

            // ---------- 分类 CRUD ----------
            var category = library.CreateCategory("测试分类", out var createdName);
            Check("新建分类", category is not null && createdName == "测试分类", createdName);

            var duplicate = library.CreateCategory("测试分类", out var duplicateName);
            Check("同名分类自动编号", duplicate is not null && duplicateName == "测试分类 2", duplicateName);

            Check("重命名分类",
                category is not null && library.RenameCategory(category.Id, "改过的分类", out var renamed)
                && renamed == "改过的分类"
                && library.Categories.Any(c => c.Name == "改过的分类"));

            var renameRejected = library.RenameCategory(category!.Id, "工具", out var renameError);
            Check("分类重名被拒绝", !renameRejected, renameError);

            // ---------- 拖入导入 ----------
            var stagingShortcut = Path.Combine(staging, "拖入的快捷方式.lnk");
            ShortcutService.CreateTestShortcut(stagingShortcut, notepad, "--m4-drag", "M4");
            var dragged = library.ImportPath(stagingShortcut, category!.Id);
            Check("拖入快捷方式只建立引用",
                dragged.Success &&
                File.Exists(stagingShortcut) &&
                dragged.Item is { Kind: "shortcut", StoredFile: "" } &&
                dragged.Item.TargetPath == stagingShortcut,
                dragged.Message);

            var arbitrary = Path.Combine(staging, "说明.bin");
            File.WriteAllText(arbitrary, "x");
            var accepted = library.ImportPath(arbitrary, category.Id);
            Check("拖入任意文件为引用",
                accepted.Success &&
                File.Exists(arbitrary) &&
                accepted.Item is { Kind: "file", StoredFile: "" } &&
                accepted.Item.TargetPath == arbitrary,
                accepted.Message);

            // ---------- 跨分类移动 ----------
            var shortcutBItem = library.AllItems.First(i => i.OriginalFileName == "记事本 B.lnk");
            var oldStored = library.GetStoredPath(shortcutBItem)!;
            Check("移动前文件在常用目录",
                oldStored.Contains(Path.DirectorySeparatorChar + common.Id + Path.DirectorySeparatorChar));

            Check("跨分类移动",
                library.MoveItem(shortcutBItem, category.Id, 0, out var moveDetail), moveDetail);

            var newStored = library.GetStoredPath(shortcutBItem)!;
            Check("文件已移动到目标分类目录",
                newStored.Contains(Path.DirectorySeparatorChar + category.Id + Path.DirectorySeparatorChar));
            Check("旧位置文件已消失", !File.Exists(oldStored));
            Check("新位置文件存在", File.Exists(newStored));
            Check("移动后目标可启动", library.GetLaunchPath(shortcutBItem) == newStored);
            Check("目标分类条目数 = 3", library.GetItems(category.Id).Count == 3,
                library.GetItems(category.Id).Count.ToString());

            // ---------- 排序 ----------
            var ordered = library.GetItems(category.Id).ToList();
            var firstId = ordered[0].Id;
            var second = ordered[1];
            Check("调整顺序", library.MoveItem(second, category.Id, 0, out var orderDetail), orderDetail);
            var reordered = library.GetItems(category.Id).ToList();
            Check("新顺序生效", reordered[0].Id == second.Id && reordered[1].Id == firstId,
                string.Join(",", reordered.Select(i => i.DisplayName)));

            // ---------- 重命名条目 ----------
            Check("重命名条目",
                library.RenameItem(shortcutBItem, "改名后的记事本", out var itemName)
                && itemName == "改名后的记事本");
            Check("空名称被拒绝", !library.RenameItem(shortcutBItem, "   ", out _));
            Check("文件不因重命名而移动", File.Exists(newStored));

            // ---------- 自定义图标 ----------
            var png = Path.Combine(staging, "custom.png");
            CreatePng(png, Colors.OrangeRed);
            var beforeIcon = shortcutBItem.IconFile;
            Check("设置自定义图标",
                library.SetCustomIcon(shortcutBItem, png, out var iconDetail), iconDetail);
            Check("自定义图标已缓存",
                shortcutBItem.IconFile is not null &&
                shortcutBItem.IconFile.StartsWith("cache/icons/custom/", StringComparison.Ordinal) &&
                File.Exists(Path.Combine(data, shortcutBItem.IconFile.Replace('/', Path.DirectorySeparatorChar))),
                shortcutBItem.IconFile ?? "null");
            Check("自定义图标与默认图标不同", shortcutBItem.IconFile != beforeIcon);
            var loaded = library.GetIcon(shortcutBItem);
            Check("自定义图标可加载", loaded is not null && loaded.PixelWidth == 96,
                loaded is null ? "null" : $"{loaded.PixelWidth}x{loaded.PixelHeight}");

            Check("恢复默认图标",
                library.SetCustomIcon(shortcutBItem, null, out var restoreIconDetail), restoreIconDetail);
            Check("默认图标路径已恢复",
                shortcutBItem.IconFile is not null &&
                !shortcutBItem.IconFile.StartsWith("cache/icons/custom/", StringComparison.Ordinal),
                shortcutBItem.IconFile ?? "null");

            // ---------- 持久化 ----------
            var reloaded = new LibraryService(data, desktop);
            var reloadedCategory = reloaded.Categories.FirstOrDefault(c => c.Id == category.Id);
            Check("重启后分类名保留", reloadedCategory?.Name == "改过的分类");
            var reloadedItem = reloaded.AllItems.FirstOrDefault(i => i.Id == shortcutBItem.Id);
            Check("重启后条目名保留", reloadedItem?.DisplayName == "改名后的记事本");
            Check("重启后顺序保留",
                reloaded.GetItems(category.Id).FirstOrDefault()?.Id == reordered[0].Id,
                string.Join(",", reloaded.GetItems(category.Id).Select(i => i.DisplayName)));

            // ---------- 移动中断的日志恢复 ----------
            var crashItem = library.AllItems.First(i => i.Kind == "url");
            var crashStored = library.GetStoredPath(crashItem)!;
            var crashFolder = Path.Combine(data, "files", category.Id);
            Directory.CreateDirectory(crashFolder);
            var crashDest = Path.Combine(crashFolder, Path.GetFileName(crashStored));
            File.Move(crashStored, crashDest);

            var journalItem = new ItemRecord
            {
                Id = crashItem.Id,
                CategoryId = category.Id,
                DisplayName = crashItem.DisplayName,
                StoredFile = Path.GetRelativePath(data, crashDest).Replace('\\', '/'),
                Kind = crashItem.Kind,
                OriginalDesktopPath = crashItem.OriginalDesktopPath,
                OriginalFileName = crashItem.OriginalFileName,
                TargetPath = crashItem.TargetPath,
                IconFile = crashItem.IconFile,
                AddedUtc = crashItem.AddedUtc,
                Order = crashItem.Order,
            };
            File.WriteAllText(
                Path.Combine(data, "journal.json"),
                JsonSerializer.Serialize(
                    new JournalEntry { Source = crashStored, Dest = crashDest, Item = journalItem },
                    AppJsonContext.Default.JournalEntry));

            var recovered = new LibraryService(data, desktop);
            var recoveredItem = recovered.AllItems.FirstOrDefault(i => i.Id == crashItem.Id);
            Check("恢复中断移动：条目未重复",
                recovered.AllItems.Count(i => i.Id == crashItem.Id) == 1);
            Check("恢复中断移动：存储路径已更新",
                recoveredItem?.StoredFile == journalItem.StoredFile,
                recoveredItem?.StoredFile ?? "null");
            Check("恢复后 journal 已清理",
                !File.Exists(Path.Combine(data, "journal.json")));

            // ---------- 删除分类 ----------
            var itemsBeforeDelete = recovered.AllItems.Count;
            var movedCount = recovered.GetItems(category.Id).Count;
            Check("删除分类",
                recovered.DeleteCategory(category.Id, out var deleteDetail), deleteDetail);
            Check("分类已移除", recovered.Categories.All(c => c.Id != category.Id));
            Check("删除分类不丢条目", recovered.AllItems.Count == itemsBeforeDelete);
            Check($"分类内 {movedCount} 项移到其它分类",
                recovered.AllItems.All(i => i.CategoryId != category.Id));
            var fallbackItem = recovered.AllItems.First(i => i.Id == shortcutBItem.Id);
            var fallbackStored = recovered.GetStoredPath(fallbackItem)!;
            Check("条目文件随分类迁移",
                File.Exists(fallbackStored) &&
                fallbackStored.Contains(Path.DirectorySeparatorChar + fallbackItem.CategoryId +
                                        Path.DirectorySeparatorChar),
                fallbackStored);

            // ---------- 至少保留一个分类 ----------
            var edgeData = Path.Combine(root, "edge");
            var edge = new LibraryService(edgeData, desktop);
            foreach (var extra in edge.Categories.Skip(1).Select(c => c.Id).ToList())
            {
                edge.DeleteCategory(extra, out _);
            }

            var lastCategory = edge.Categories.Single();
            Check("最后一个分类不可删除",
                !edge.DeleteCategory(lastCategory.Id, out var lastError), lastError);
            Check("最后一个分类仍然存在", edge.Categories.Count == 1);
        }
        catch (Exception ex)
        {
            log.AppendLine("FATAL: " + ex);
            failures++;
        }

        return Finish(log, logPath, failures, root);
    }

    private static void CreatePng(string path, Color color)
    {
        const int size = 16;
        var bitmap = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < size * size; i++)
        {
            pixels[i * 4] = color.B;
            pixels[i * 4 + 1] = color.G;
            pixels[i * 4 + 2] = color.R;
            pixels[i * 4 + 3] = color.A;
        }

        bitmap.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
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
