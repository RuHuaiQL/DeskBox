using System.IO;
using System.Text;
using System.Text.Json;
using DeskBox.Models;

namespace DeskBox.Services;

/// <summary>M7 数据层验证：分类排序、停靠设置与边缘归一化。</summary>
public static class M7Verifier
{
    public static int Run()
    {
        var log = new StringBuilder();
        var failures = 0;
        var logPath = Path.Combine(Path.GetTempPath(), "deskbox-m7.log");
        var root = Path.Combine(Path.GetTempPath(), "DeskBoxM7_" + Guid.NewGuid().ToString("N")[..8]);
        var data = Path.Combine(root, "data");
        var desktop = Path.Combine(root, "desktop");

        void Check(string name, bool ok, string detail = "")
        {
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(string.IsNullOrEmpty(detail) ? "" : "  " + detail)}");
            if (!ok) failures++;
        }

        try
        {
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(desktop);
            log.AppendLine($"M7 verifier · {DateTime.Now:O}");
            log.AppendLine();

            Check("边缘归一化 right", WindowPlacement.NormalizeEdge("right") == "right");
            Check("边缘归一化 left", WindowPlacement.NormalizeEdge("left") == "left");
            Check("边缘归一化 top", WindowPlacement.NormalizeEdge("top") == "top");
            Check("边缘归一化 bottom", WindowPlacement.NormalizeEdge("bottom") == "bottom");
            Check("未知边缘回退 right", WindowPlacement.NormalizeEdge("diagonal") == "right");
            Check("空边缘回退 right", WindowPlacement.NormalizeEdge(null) == "right");

            var settings = new AppSettings { BallEdge = "top", BallTopRatio = 0.25 };
            var json = JsonSerializer.Serialize(settings, AppJsonContext.Default.AppSettings);
            var back = JsonSerializer.Deserialize(json, AppJsonContext.Default.AppSettings);
            Check("停靠设置序列化", back is not null &&
                                    back.BallEdge == "top" &&
                                    Math.Abs(back.BallTopRatio - 0.25) < 0.0001,
                json.Replace(Environment.NewLine, " "));

            var library = new LibraryService(data, desktop);
            var created = library.CreateCategory("测试", out _);
            Check("创建测试分类", created is not null);

            var names = library.Categories.Select(c => c.Name).ToList();
            Check("初始分类顺序", names.SequenceEqual(new[] { "常用", "工具", "游戏", "测试" }),
                string.Join(",", names));

            var tools = library.Categories.First(c => c.Name == "工具");
            Check("移动「工具」到索引 2",
                library.MoveCategory(tools.Id, 2, out var detail), detail);
            names = library.Categories.Select(c => c.Name).ToList();
            Check("移动后顺序", names.SequenceEqual(new[] { "常用", "游戏", "工具", "测试" }),
                string.Join(",", names));

            var test = library.Categories.First(c => c.Name == "测试");
            Check("移动「测试」到最前",
                library.MoveCategory(test.Id, 0, out detail), detail);
            names = library.Categories.Select(c => c.Name).ToList();
            Check("再次移动后顺序", names.SequenceEqual(new[] { "测试", "常用", "游戏", "工具" }),
                string.Join(",", names));

            Check("不存在的分类被拒绝", !library.MoveCategory("c_missing", 0, out var missing), missing);

            var reloaded = new LibraryService(data, desktop);
            names = reloaded.Categories.Select(c => c.Name).ToList();
            Check("重启后顺序保持", names.SequenceEqual(new[] { "测试", "常用", "游戏", "工具" }),
                string.Join(",", names));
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
