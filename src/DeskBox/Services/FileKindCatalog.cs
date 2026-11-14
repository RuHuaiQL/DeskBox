using System.IO;

namespace DeskBox.Services;

/// <summary>
/// 任意文件类型的统一分类与显示标签。导入、桌面扫描、条目提示共用，避免多处扩展名表漂移。
/// </summary>
public static class FileKindCatalog
{
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".json", ".xml", ".csv", ".ini",
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico",
    };

    private static readonly Dictionary<string, string> SpecialLabels =
        new(StringComparer.OrdinalIgnoreCase)
        {
            [".msc"] = "管理单元",
            [".cpl"] = "控制面板项",
            [".bat"] = "批处理",
            [".cmd"] = "批处理",
            [".ps1"] = "PowerShell 脚本",
            [".pdf"] = "PDF 文档",
            [".doc"] = "Word 文档",
            [".docx"] = "Word 文档",
            [".xls"] = "Excel 表格",
            [".xlsx"] = "Excel 表格",
            [".ppt"] = "演示文稿",
            [".pptx"] = "演示文稿",
            [".zip"] = "压缩包",
            [".7z"] = "压缩包",
            [".rar"] = "压缩包",
            [".mp3"] = "音频",
            [".wav"] = "音频",
            [".flac"] = "音频",
            [".mp4"] = "视频",
            [".mkv"] = "视频",
            [".avi"] = "视频",
        };

    public static bool IsText(string? extension) =>
        !string.IsNullOrEmpty(extension) && TextExtensions.Contains(extension);

    public static bool IsImage(string? extension) =>
        !string.IsNullOrEmpty(extension) && ImageExtensions.Contains(extension);

    public static string SafeExtension(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetExtension(path) ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    /// <summary>导入/扫描时使用的类型标签。</summary>
    public static string TypeLabel(string? extension)
    {
        if (IsText(extension))
        {
            return "文本";
        }

        if (IsImage(extension))
        {
            return "图片";
        }

        if (!string.IsNullOrEmpty(extension) &&
            SpecialLabels.TryGetValue(extension, out var label))
        {
            return label;
        }

        var bare = (extension ?? string.Empty).TrimStart('.');
        return bare.Length > 0 ? $"{bare.ToUpperInvariant()} 文件" : "文件";
    }

    public static string KindForPath(string path)
    {
        if (Directory.Exists(path))
        {
            return "folder";
        }

        return SafeExtension(path).ToLowerInvariant() switch
        {
            ".lnk" => "shortcut",
            ".url" => "url",
            ".exe" => "exe",
            _ => "file",
        };
    }

    public static string DisplayLabel(string? kind, string? extension)
    {
        return kind switch
        {
            "shortcut" => "快捷方式",
            "url" => "网址",
            "exe" => "程序",
            "folder" => "文件夹",
            "file" => TypeLabel(extension),
            _ => "项目",
        };
    }
}
