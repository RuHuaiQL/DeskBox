using System.IO;
using System.Text;
using System.Text.Json;
using DeskBox.Models;

namespace DeskBox.Services;

/// <summary>M6 数据层验证：图标缓存清理（孤儿/过期/容量上限）与启动集成。</summary>
public static class M6Verifier
{
    public static int Run()
    {
        var log = new StringBuilder();
        var failures = 0;
        var logPath = Path.Combine(Path.GetTempPath(), "deskbox-m6.log");
        var root = Path.Combine(Path.GetTempPath(), "DeskBoxM6_" + Guid.NewGuid().ToString("N")[..8]);

        void Check(string name, bool ok, string detail = "")
        {
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(string.IsNullOrEmpty(detail) ? "" : "  " + detail)}");
            if (!ok) failures++;
        }

        try
        {
            log.AppendLine($"M6 verifier · {DateTime.Now:O}");
            log.AppendLine($"root={root}");
            log.AppendLine();

            var data = Path.Combine(root, "data");
            var cache = Path.Combine(data, "cache", "icons");
            Directory.CreateDirectory(Path.Combine(cache, "ref"));
            Directory.CreateDirectory(Path.Combine(cache, "aa"));
            Directory.CreateDirectory(Path.Combine(cache, "bb"));
            Directory.CreateDirectory(Path.Combine(cache, "custom"));

            var referenced = Path.Combine(cache, "ref", "ref.png");
            var referencedCustom = Path.Combine(cache, "custom", "item_keep.png");
            var orphanCustom = Path.Combine(cache, "custom", "item_gone.png");
            var oldAuto = Path.Combine(cache, "aa", "old.png");
            var recentA = Path.Combine(cache, "bb", "r1.png");
            var recentB = Path.Combine(cache, "bb", "r2.png");
            var recentC = Path.Combine(cache, "bb", "r3.png");

            foreach (var file in new[]
                     {
                         referenced, referencedCustom, orphanCustom, oldAuto, recentA, recentB, recentC,
                     })
            {
                File.WriteAllText(file, "x");
            }

            var now = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(oldAuto, now.AddDays(-40));
            File.SetLastWriteTimeUtc(recentA, now.AddMinutes(-3));
            File.SetLastWriteTimeUtc(recentB, now.AddMinutes(-2));
            File.SetLastWriteTimeUtc(recentC, now.AddMinutes(-1));

            var icons = new IconCacheService(data);
            icons.Prune(
                new[] { "cache/icons/ref/ref.png", "cache/icons/custom/item_keep.png" },
                maxUnreferenced: 2,
                maxAgeDays: 30);

            Check("保留被引用的自动图标", File.Exists(referenced));
            Check("保留被引用的自定义图标", File.Exists(referencedCustom));
            Check("删除孤儿自定义图标", !File.Exists(orphanCustom));
            Check("删除过期自动图标", !File.Exists(oldAuto));
            var recentRemaining = new[] { recentA, recentB, recentC }.Count(File.Exists);
            Check("未引用缓存数量上限生效", recentRemaining == 2, $"remaining={recentRemaining}");
            Check("保留最新未引用图标", File.Exists(recentC));

            // 集成：LibraryService 启动时自动清理
            var data2 = Path.Combine(root, "data2");
            var cache2 = Path.Combine(data2, "cache", "icons");
            Directory.CreateDirectory(Path.Combine(cache2, "keep"));
            Directory.CreateDirectory(Path.Combine(cache2, "custom"));
            var keep = Path.Combine(cache2, "keep", "keep.png");
            var orphan2 = Path.Combine(cache2, "custom", "removed_item.png");
            File.WriteAllText(keep, "x");
            File.WriteAllText(orphan2, "x");

            var document = new LibraryDocument
            {
                Categories = new List<CategoryRecord>
                {
                    new() { Id = "c_common", Name = "常用", Order = 0 },
                },
                Items = new List<ItemRecord>
                {
                    new()
                    {
                        Id = "i1",
                        CategoryId = "c_common",
                        DisplayName = "测试",
                        Kind = "exe",
                        IconFile = "cache/icons/keep/keep.png",
                        Order = 0,
                    },
                },
            };
            File.WriteAllText(
                Path.Combine(data2, "library.json"),
                JsonSerializer.Serialize(document, AppJsonContext.Default.LibraryDocument));

            var desktop = Path.Combine(root, "desktop");
            Directory.CreateDirectory(desktop);
            _ = new LibraryService(data2, desktop);

            Check("LibraryService 启动清理孤儿图标", !File.Exists(orphan2));
            Check("LibraryService 保留条目图标", File.Exists(keep));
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
