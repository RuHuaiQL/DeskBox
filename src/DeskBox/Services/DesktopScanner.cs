using System.IO;

namespace DeskBox.Services;

public sealed record DesktopCandidate(
    string Path,
    string Name,
    string Kind,
    string TypeLabel,
    string SourceLabel,
    bool IsDirectory);

public static class DesktopScanner
{
    public static List<DesktopCandidate> Scan()
    {
        var candidates = new List<DesktopCandidate>();
        AddDirectory(candidates, AppPaths.DesktopDirectory, "桌面");
        AddDirectory(candidates, AppPaths.PublicDesktopDirectory, "公共桌面");

        return candidates
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public static List<DesktopCandidate> ScanDirectory(string directory, string sourceLabel)
    {
        var candidates = new List<DesktopCandidate>();
        AddDirectory(candidates, directory, sourceLabel);
        return candidates
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static void AddDirectory(
        List<DesktopCandidate> candidates, string directory, string sourceLabel)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return;
        }

        IEnumerable<string> entries;
        try
        {
            entries = Directory.EnumerateFileSystemEntries(directory);
        }
        catch (Exception)
        {
            return;
        }

        foreach (var path in entries)
        {
            try
            {
                var attributes = File.GetAttributes(path);
                if ((attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0)
                {
                    continue;
                }

                var fileName = Path.GetFileName(path);
                if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var isDirectory = (attributes & FileAttributes.Directory) != 0;
                if (isDirectory)
                {
                    candidates.Add(new DesktopCandidate(
                        path, fileName, "folder", "文件夹", sourceLabel, true));
                    continue;
                }

                var extension = FileKindCatalog.SafeExtension(path);
                var kind = FileKindCatalog.KindForPath(path);
                var typeLabel = FileKindCatalog.DisplayLabel(kind, extension);

                candidates.Add(new DesktopCandidate(
                    path,
                    Path.GetFileNameWithoutExtension(path),
                    kind,
                    typeLabel,
                    sourceLabel,
                    false));
            }
            catch (Exception)
            {
                // 单个条目无法读取时跳过。
            }
        }
    }
}
