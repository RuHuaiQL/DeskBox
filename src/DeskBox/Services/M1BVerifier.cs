using System.IO;
using System.Text;

namespace DeskBox.Services;

/// <summary>
/// M1 可行性验证：桌面图标切换、.lnk 相对路径改写。
/// 通过 `DeskBox.exe --m1b-test` 运行，结果写入 %TEMP%\deskbox-m1b.log。
/// </summary>
public static class M1BVerifier
{
    public static int Run()
    {
        var log = new StringBuilder();
        var pass = true;
        var logPath = Path.Combine(Path.GetTempPath(), "deskbox-m1b.log");

        try
        {
            log.AppendLine($"DeskBox M1B verifier · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            log.AppendLine($"OS: {Environment.OSVersion.VersionString} · 64bit={Environment.Is64BitProcess}");
            log.AppendLine();

            log.AppendLine("== 1. 桌面图标 ==");
            pass &= TestDesktopIcons(log);
            log.AppendLine();

            log.AppendLine("== 2. 快捷方式相对路径 ==");
            pass &= TestShortcut(log);
        }
        catch (Exception ex)
        {
            pass = false;
            log.AppendLine("FATAL: " + ex);
        }
        finally
        {
            try
            {
                File.WriteAllText(logPath, log.ToString());
                File.AppendAllText(
                    logPath,
                    Environment.NewLine + $"RESULT: {(pass ? "PASS" : "FAIL")}" + Environment.NewLine);
            }
            catch (Exception)
            {
                // 日志写入失败时无法进一步处理。
            }
        }

        return pass ? 0 : 1;
    }

    private static bool TestDesktopIcons(StringBuilder log)
    {
        var initial = DesktopIconService.TryGetVisible(out var initialDetail);
        log.AppendLine($"初始状态: {Format(initial)}");
        log.AppendLine($"  {initialDetail}");

        if (!initial.HasValue)
        {
            log.AppendLine("结果: FAIL（无法确定状态，未执行切换，避免盲目操作）");
            return false;
        }

        var pass = true;

        try
        {
            var target = !initial.Value;
            var set = DesktopIconService.SetVisible(target, out var setDetail);
            var after = DesktopIconService.TryGetVisible(out var afterDetail);
            var ok = set && after == target;
            pass &= ok;

            log.AppendLine($"切换到{(target ? "显示" : "隐藏")}: {(ok ? "PASS" : "FAIL")}");
            log.AppendLine($"  {setDetail}");
            log.AppendLine($"  复核: {Format(after)} · {afterDetail}");
        }
        finally
        {
            var restored = DesktopIconService.SetVisible(initial.Value, out var restoreDetail);
            var check = DesktopIconService.TryGetVisible(out var checkDetail);
            var ok = restored && check == initial.Value;
            pass &= ok;

            log.AppendLine($"恢复初始状态: {(ok ? "PASS" : "FAIL")}");
            log.AppendLine($"  {restoreDetail}");
            log.AppendLine($"  复核: {Format(check)} · {checkDetail}");
        }

        log.AppendLine($"结果: {(pass ? "PASS" : "FAIL")}");
        return pass;
    }

    private static bool TestShortcut(StringBuilder log)
    {
        var baseDir = Path.Combine(
            Path.GetTempPath(), "DeskBoxM1B_" + Guid.NewGuid().ToString("N")[..8]);
        var appDir = Path.Combine(baseDir, "app");
        var movedDir = Path.Combine(baseDir, "moved");

        Directory.CreateDirectory(appDir);
        Directory.CreateDirectory(movedDir);

        var target = Path.Combine(appDir, "target.exe");
        File.WriteAllBytes(target, Array.Empty<byte>());

        var control = Path.Combine(appDir, "control.lnk");
        var rewrite = Path.Combine(appDir, "rewrite.lnk");

        try
        {
            // SetPath 使用绝对目标；SetRelativePath 会额外写入相对路径提示，
            // 用来验证“移动 → 在目标位置改写为绝对路径”的完整导入流程。
            var created =
                ShortcutService.CreateTestShortcut(
                    control, target, "--control", "M1B control") &&
                ShortcutService.CreateTestShortcut(
                    rewrite, target, "--rewrite", "M1B rewrite");

            log.AppendLine($"创建测试快捷方式: {(created ? "OK" : "FAIL")}");
            if (!created)
            {
                return false;
            }

            var beforeControl = ShortcutService.Read(control);
            var beforeRewrite = ShortcutService.Read(rewrite);

            log.AppendLine($"原始 control: raw={beforeControl?.RawTarget ?? "null"}");
            log.AppendLine($"                resolved={beforeControl?.ResolvedTarget ?? "null"}");
            log.AppendLine($"原始 rewrite: raw={beforeRewrite?.RawTarget ?? "null"}");
            log.AppendLine($"                args={beforeRewrite?.Arguments ?? "null"} workdir={beforeRewrite?.WorkingDirectory ?? "null"}");

            var absolute = beforeControl?.ResolvedTarget;
            if (string.IsNullOrWhiteSpace(absolute))
            {
                log.AppendLine("结果: FAIL（无法解析原始目标）");
                return false;
            }

            var controlMoved = Path.Combine(movedDir, "control.lnk");
            var rewriteMoved = Path.Combine(movedDir, "rewrite.lnk");
            File.Move(control, controlMoved);
            File.Move(rewrite, rewriteMoved);

            var rewriteOk = ShortcutService.SetAbsoluteTarget(rewriteMoved, absolute);
            log.AppendLine($"将 rewrite.lnk 改写为绝对路径: {(rewriteOk ? "OK" : "FAIL")}");

            var controlAfter = ShortcutService.Read(controlMoved);
            var rewriteAfter = ShortcutService.Read(rewriteMoved);

            log.AppendLine($"移动后 control: raw={controlAfter?.RawTarget ?? "null"}");
            log.AppendLine($"                resolved={controlAfter?.ResolvedTarget ?? "null"}");
            log.AppendLine($"移动后 rewrite: raw={rewriteAfter?.RawTarget ?? "null"}");
            log.AppendLine($"                resolved={rewriteAfter?.ResolvedTarget ?? "null"}");

            var controlStillResolves = string.Equals(
                controlAfter?.ResolvedTarget, absolute, StringComparison.OrdinalIgnoreCase);
            var rewriteResolves = string.Equals(
                rewriteAfter?.ResolvedTarget, absolute, StringComparison.OrdinalIgnoreCase);
            var targetExists = File.Exists(rewriteAfter?.ResolvedTarget ?? string.Empty);
            var argsPreserved = beforeRewrite?.Arguments == rewriteAfter?.Arguments;
            var workDirPreserved = string.Equals(
                beforeRewrite?.WorkingDirectory,
                rewriteAfter?.WorkingDirectory,
                StringComparison.OrdinalIgnoreCase);

            log.AppendLine($"对照（未改写）仍解析到原目标: {controlStillResolves}（信息性，不参与判定）");
            log.AppendLine($"改写后解析到原目标: {rewriteResolves}；目标存在: {targetExists}");
            log.AppendLine($"参数保留: {argsPreserved}；工作目录保留: {workDirPreserved}");

            var pass = rewriteOk && rewriteResolves && targetExists && argsPreserved && workDirPreserved;
            log.AppendLine($"结果: {(pass ? "PASS" : "FAIL")}");
            return pass;
        }
        finally
        {
            try
            {
                Directory.Delete(baseDir, true);
            }
            catch (Exception ex)
            {
                log.AppendLine($"清理临时目录失败: {ex.Message}");
            }
        }
    }

    private static string Format(bool? value)
        => value switch
        {
            true => "显示",
            false => "隐藏",
            null => "未知",
        };
}
