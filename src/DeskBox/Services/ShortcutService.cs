using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using DeskBox.Interop;

namespace DeskBox.Services;

public sealed record ShortcutDetails(
    string LinkPath,
    string? RawTarget,
    string? ResolvedTarget,
    string? Arguments,
    string? WorkingDirectory,
    string? Description,
    string? IconPath,
    int IconIndex,
    short Hotkey,
    int ShowCommand);

/// <summary>
/// 读写 .lnk。关键点：快捷方式可能保存“相对目标路径”，
/// 一旦把 .lnk 移动到别的目录就会失效；导入收纳前必须解析成绝对路径。
/// </summary>
public static class ShortcutService
{
    private const int BufferSize = 1024;

    public static ShortcutDetails? Read(string linkPath)
    {
        IShellLinkW? link = null;
        try
        {
            link = ShellLinkInterop.Create();
            var persist = (IPersistFile)link;
            if (persist.Load(linkPath, ShellLinkInterop.StgmRead) < 0)
            {
                return null;
            }

            var rawTarget = GetPath(link, ShellLinkInterop.SlgpRawPath);
            var resolved = GetPath(link, 0);
            var baseDirectory = Path.GetDirectoryName(Path.GetFullPath(linkPath))!;

            var arguments = ReadText((sb, cap) => link.GetArguments(sb, cap));
            var workingDirectory = ReadText((sb, cap) => link.GetWorkingDirectory(sb, cap));
            var description = ReadText((sb, cap) => link.GetDescription(sb, cap));

            var iconBuffer = new StringBuilder(BufferSize);
            link.GetIconLocation(iconBuffer, iconBuffer.Capacity, out var iconIndex);
            var iconPath = NullIfEmpty(iconBuffer.ToString());

            link.GetHotkey(out var hotkey);
            link.GetShowCmd(out var showCommand);

            return new ShortcutDetails(
                linkPath,
                rawTarget,
                NormalizeTarget(string.IsNullOrWhiteSpace(resolved) ? rawTarget : resolved, baseDirectory),
                NullIfEmpty(arguments),
                NullIfEmpty(workingDirectory),
                NullIfEmpty(description),
                iconPath,
                iconIndex,
                hotkey,
                showCommand);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            Release(link);
        }
    }

    public static string? ResolveTarget(string linkPath) => Read(linkPath)?.ResolvedTarget;

    /// <summary>
    /// 把 .lnk 的目标改写为绝对路径，并尽量清除相对路径提示。
    /// 保留参数、工作目录、图标、热键、显示方式与描述。
    /// </summary>
    public static bool SetAbsoluteTarget(string linkPath, string absoluteTarget)
    {
        if (string.IsNullOrWhiteSpace(absoluteTarget) || !Path.IsPathRooted(absoluteTarget))
        {
            return false;
        }

        IShellLinkW? link = null;
        try
        {
            link = ShellLinkInterop.Create();
            var persist = (IPersistFile)link;
            if (persist.Load(linkPath, ShellLinkInterop.StgmReadWrite) < 0)
            {
                return false;
            }

            if (link.SetPath(absoluteTarget) < 0)
            {
                return false;
            }

            // 尽力清除旧的相对路径提示；失败也不影响绝对路径回退。
            link.SetRelativePath(string.Empty, 0);

            return persist.Save(linkPath, true) >= 0;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            Release(link);
        }
    }

    /// <summary>仅用于 M1 验证：创建一个带相对路径提示的快捷方式。</summary>
    public static bool CreateTestShortcut(
        string linkPath, string targetPath, string arguments, string description,
        bool storeRelativeTarget = false)
    {
        IShellLinkW? link = null;
        try
        {
            link = ShellLinkInterop.Create();
            var pathToStore = storeRelativeTarget ? Path.GetFileName(targetPath) : targetPath;
            if (link.SetPath(pathToStore) < 0) return false;
            link.SetWorkingDirectory(Path.GetDirectoryName(targetPath) ?? string.Empty);
            link.SetArguments(arguments);
            link.SetDescription(description);

            // 以 .lnk 自身位置为基准生成相对路径提示。
            link.SetRelativePath(linkPath, 0);

            var persist = (IPersistFile)link;
            return persist.Save(linkPath, true) >= 0;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            Release(link);
        }
    }

    private static string? GetPath(IShellLinkW link, uint flags)
    {
        var buffer = new StringBuilder(BufferSize);
        var hr = link.GetPath(buffer, buffer.Capacity, IntPtr.Zero, flags);
        return hr < 0 ? null : NullIfEmpty(buffer.ToString());
    }

    private static string? ReadText(Func<StringBuilder, int, int> reader)
    {
        var buffer = new StringBuilder(BufferSize);
        reader(buffer, buffer.Capacity);
        return NullIfEmpty(buffer.ToString());
    }

    private static string? NormalizeTarget(string? target, string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }

        var expanded = Environment.ExpandEnvironmentVariables(target.Trim());
        if (expanded.Length == 0)
        {
            return null;
        }

        if (!Path.IsPathRooted(expanded))
        {
            expanded = Path.GetFullPath(Path.Combine(baseDirectory, expanded));
        }

        return expanded;
    }

    private static string? NullIfEmpty(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void Release(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            try
            {
                Marshal.FinalReleaseComObject(comObject);
            }
            catch (Exception)
            {
                // 忽略释放阶段的异常。
            }
        }
    }
}
