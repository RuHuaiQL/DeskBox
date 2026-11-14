using System.IO;
using System.Windows.Media.Imaging;
using DeskBox.Models;

namespace DeskBox.Services;

public enum PixelIconKind
{
    Calculator,
    Explorer,
    Settings,
    Edge,
    RecycleBin,
    Text,
    Image,
    Terminal,
    TaskManager,
    ControlPanel,
    Services,
    DeviceManager,
    DiskManagement,
    SnippingTool,
}

/// <summary>常见第三方应用的高清品牌默认图标（非像素画，使用平滑缩放）。</summary>
public enum BrandIconKind
{
    Qq,
    Bilibili,
    WeChat,
    Douyin,
    CloudMusic,
}

/// <summary>
/// 把计算器、资源管理器、设置、Edge、回收站、文本、图片、终端等
/// 常见目标映射到内置像素图标；QQ/哔哩哔哩/微信/抖音/网易云音乐使用品牌图标。
/// 只在显示层生效，不写入 library.json。
/// </summary>
public static class AppIconMapService
{
    private static readonly Dictionary<PixelIconKind, BitmapImage> Cache = new();
    private static readonly Dictionary<BrandIconKind, BitmapImage> BrandCache = new();
    private static readonly object Gate = new();

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".json", ".xml", ".csv", ".ini",
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".ico",
    };

    private static readonly HashSet<string> TerminalNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "wt.exe",
        "windowsterminal.exe", "conhost.exe", "openconsole.exe",
    };

    public static bool IsCustomIcon(ItemRecord item)
    {
        return !string.IsNullOrWhiteSpace(item.IconFile) &&
               item.IconFile.Replace('\\', '/')
                   .StartsWith("cache/icons/custom/", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryMatch(ItemRecord item, out PixelIconKind kind)
    {
        return TryMatch(item, null, out kind);
    }

    /// <summary>
    /// <paramref name="urlTarget"/> 是 .url 文件里记录的 URL。
    /// 只有 http/https 网页才使用 Edge 图标；steam://、fevergames:// 等
    /// 应用协议保留各自原有的图标。
    /// </summary>
    public static bool TryMatch(ItemRecord item, string? urlTarget, out PixelIconKind kind)
    {
        kind = PixelIconKind.Explorer;

        var kindName = item.Kind ?? string.Empty;
        var target = item.TargetPath ?? string.Empty;
        var fileName = SafeFileName(target);
        var extension = Path.GetExtension(
            string.IsNullOrWhiteSpace(target) ? item.OriginalFileName : target);
        var display = item.DisplayName ?? string.Empty;
        var original = item.OriginalFileName ?? string.Empty;

        if (kindName.Equals("url", StringComparison.OrdinalIgnoreCase))
        {
            if (!IsWebUrl(urlTarget))
            {
                return false;
            }

            kind = PixelIconKind.Edge;
            return true;
        }

        if (kindName.Equals("folder", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.Explorer;
            return true;
        }

        // 文本 / 图片引用文件
        if (kindName.Equals("file", StringComparison.OrdinalIgnoreCase))
        {
            if (TextExtensions.Contains(extension))
            {
                kind = PixelIconKind.Text;
                return true;
            }

            if (ImageExtensions.Contains(extension))
            {
                kind = PixelIconKind.Image;
                return true;
            }
        }

        // 目标程序优先
        if (fileName.Equals("calc.exe", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("calculator.exe", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("calculatorapp.exe", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.Calculator;
            return true;
        }

        if (fileName.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.Explorer;
            return true;
        }

        if (fileName.Equals("systemsettings.exe", StringComparison.OrdinalIgnoreCase) ||
            target.Contains("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.Settings;
            return true;
        }

        if (fileName.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("msedgewebview2.exe", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.Edge;
            return true;
        }

        if (TerminalNames.Contains(fileName))
        {
            kind = PixelIconKind.Terminal;
            return true;
        }

        if (fileName.Equals("notepad.exe", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.Text;
            return true;
        }

        if (fileName.Equals("mspaint.exe", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("microsoft.photos.exe", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.Image;
            return true;
        }

        if (fileName.Equals("taskmgr.exe", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.TaskManager;
            return true;
        }

        if (fileName.Equals("control.exe", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.ControlPanel;
            return true;
        }

        if (fileName.Equals("services.msc", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("services.exe", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.Services;
            return true;
        }

        if (fileName.Equals("devmgmt.msc", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("hdwwiz.cpl", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.DeviceManager;
            return true;
        }

        if (fileName.Equals("diskmgmt.msc", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.DiskManagement;
            return true;
        }

        if (fileName.Equals("snippingtool.exe", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("screenclippinghost.exe", StringComparison.OrdinalIgnoreCase))
        {
            kind = PixelIconKind.SnippingTool;
            return true;
        }

        // 快捷方式实际指向文件夹
        if (kindName.Equals("shortcut", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(target) &&
            Directory.Exists(target))
        {
            kind = PixelIconKind.Explorer;
            return true;
        }

        // 扩展名兜底
        if (TextExtensions.Contains(extension))
        {
            kind = PixelIconKind.Text;
            return true;
        }

        if (ImageExtensions.Contains(extension))
        {
            kind = PixelIconKind.Image;
            return true;
        }

        // 名称兜底（仅程序/快捷方式/网址，避免把“设置”文件夹之类的普通项目误映射）
        if (kindName is "shortcut" or "url" or "exe")
        {
            var name = display + " " + original;
            if (name.Contains("计算器", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("calculator", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.Calculator;
                return true;
            }

            if (name.Contains("文件资源管理器", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("资源管理器", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("file explorer", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("此电脑", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.Explorer;
                return true;
            }

            if (name.Contains("回收站", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("recycle bin", StringComparison.OrdinalIgnoreCase) ||
                target.Contains("645FF040-5081-101B-9F08-00AA002F954E", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.RecycleBin;
                return true;
            }

            if (name.Contains("终端", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("命令提示符", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("powershell", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("terminal", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.Terminal;
                return true;
            }

            if (name.Contains("任务管理器", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("task manager", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.TaskManager;
                return true;
            }

            if (name.Contains("控制面板", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("control panel", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.ControlPanel;
                return true;
            }

            // “服务”只做精确名称匹配，避免把“服务器”等条目映射成服务管理。
            if (display.Trim().Equals("服务", StringComparison.OrdinalIgnoreCase) ||
                display.Trim().Equals("services", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.Services;
                return true;
            }

            if (name.Contains("设备管理器", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("device manager", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.DeviceManager;
                return true;
            }

            if (name.Contains("磁盘管理", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("disk management", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.DiskManagement;
                return true;
            }

            if (name.Contains("截图工具", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("snipping tool", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.SnippingTool;
                return true;
            }

            // 不做宽泛的 "edge" 包含匹配：knowledge、hedge 等名称也会命中。
            if (name.Contains("microsoft edge", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("edge浏览器", StringComparison.OrdinalIgnoreCase) ||
                name.Trim().Equals("edge", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.Edge;
                return true;
            }

            if (name.Contains("设置", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("settings", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.Settings;
                return true;
            }

            if (name.Contains("记事本", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("notepad", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.Text;
                return true;
            }

            if (name.Contains("图片", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("照片", StringComparison.OrdinalIgnoreCase) ||
                name.Contains("photos", StringComparison.OrdinalIgnoreCase))
            {
                kind = PixelIconKind.Image;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// QQ / 哔哩哔哩 / 微信 / 抖音 / 网易云音乐的品牌默认图标。
    /// 用户自定义图标在 LibraryService 层优先，不会被这里覆盖。
    /// </summary>
    public static bool TryGetBrandIcon(ItemRecord item, out BitmapImage icon)
    {
        if (TryMatchBrand(item, out var kind))
        {
            icon = GetBrandIcon(kind);
            return true;
        }

        icon = null!;
        return false;
    }

    public static bool TryMatchBrand(ItemRecord item, out BrandIconKind kind)
    {
        kind = BrandIconKind.Qq;
        var kindName = item.Kind ?? string.Empty;
        var target = item.TargetPath ?? string.Empty;
        var fileName = SafeFileName(target);
        var display = (item.DisplayName ?? string.Empty).Trim();
        var originalStem = string.Empty;
        try
        {
            originalStem = Path.GetFileNameWithoutExtension(item.OriginalFileName ?? string.Empty)
                .Trim();
        }
        catch (Exception)
        {
            // 保持空值。
        }

        var allowName = kindName is "shortcut" or "url" or "exe";

        if (fileName.Equals("qq.exe", StringComparison.OrdinalIgnoreCase) ||
            (allowName && (display.Equals("QQ", StringComparison.OrdinalIgnoreCase) ||
                           originalStem.Equals("QQ", StringComparison.OrdinalIgnoreCase))))
        {
            kind = BrandIconKind.Qq;
            return true;
        }

        if (fileName.Contains("bilibili", StringComparison.OrdinalIgnoreCase) ||
            fileName.Contains("哔哩哔哩", StringComparison.OrdinalIgnoreCase) ||
            (allowName &&
             (display.Contains("bilibili", StringComparison.OrdinalIgnoreCase) ||
              display.Contains("哔哩哔哩", StringComparison.OrdinalIgnoreCase))))
        {
            kind = BrandIconKind.Bilibili;
            return true;
        }

        // 企业微信不是普通微信，避免误映射。
        if (fileName.Equals("wxwork.exe", StringComparison.OrdinalIgnoreCase) ||
            display.Contains("企业微信", StringComparison.OrdinalIgnoreCase) ||
            display.Contains("wechat work", StringComparison.OrdinalIgnoreCase) ||
            display.Contains("wecom", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (fileName.Equals("wechat.exe", StringComparison.OrdinalIgnoreCase) ||
            fileName.Equals("weixin.exe", StringComparison.OrdinalIgnoreCase) ||
            (allowName &&
             (display.Equals("微信", StringComparison.OrdinalIgnoreCase) ||
              display.Equals("WeChat", StringComparison.OrdinalIgnoreCase))))
        {
            kind = BrandIconKind.WeChat;
            return true;
        }

        if (fileName.Contains("douyin", StringComparison.OrdinalIgnoreCase) ||
            (allowName &&
             (display.Contains("抖音", StringComparison.OrdinalIgnoreCase) ||
              display.Contains("douyin", StringComparison.OrdinalIgnoreCase))))
        {
            kind = BrandIconKind.Douyin;
            return true;
        }

        if (fileName.Contains("cloudmusic", StringComparison.OrdinalIgnoreCase) ||
            (allowName &&
             (display.Contains("网易云音乐", StringComparison.OrdinalIgnoreCase) ||
              display.Contains("netease cloud music", StringComparison.OrdinalIgnoreCase) ||
              display.Contains("cloudmusic", StringComparison.OrdinalIgnoreCase))))
        {
            kind = BrandIconKind.CloudMusic;
            return true;
        }

        return false;
    }

    public static BitmapImage GetBrandIcon(BrandIconKind kind)
    {
        lock (Gate)
        {
            if (BrandCache.TryGetValue(kind, out var cached))
            {
                return cached;
            }

            var fileName = kind switch
            {
                BrandIconKind.Bilibili => "bilibili.png",
                BrandIconKind.WeChat => "wechat.png",
                BrandIconKind.Douyin => "douyin.png",
                BrandIconKind.CloudMusic => "cloudmusic.png",
                _ => "qq.png",
            };

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(
                $"pack://application:,,,/DeskBox;component/Assets/AppIcons/{fileName}",
                UriKind.Absolute);
            image.EndInit();
            image.Freeze();

            BrandCache[kind] = image;
            return image;
        }
    }

    public static bool TryGetIcon(ItemRecord item, out BitmapImage icon)
    {
        return TryGetIcon(item, null, out icon);
    }

    public static bool TryGetIcon(ItemRecord item, string? urlTarget, out BitmapImage icon)
    {
        if (TryMatch(item, urlTarget, out var kind))
        {
            icon = GetIcon(kind);
            return true;
        }

        icon = null!;
        return false;
    }

    /// <summary>判断一个图标实例是否来自内置像素图标缓存（用于选择最近邻缩放）。</summary>
    public static bool IsPixelIconImage(BitmapImage? icon)
    {
        if (icon is null)
        {
            return false;
        }

        lock (Gate)
        {
            foreach (var cached in Cache.Values)
            {
                if (ReferenceEquals(cached, icon))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsWebUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri) &&
               (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
    }

    public static BitmapImage GetIcon(PixelIconKind kind)
    {
        lock (Gate)
        {
            if (Cache.TryGetValue(kind, out var cached))
            {
                return cached;
            }

            var fileName = FileNameFor(kind);

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(
                $"pack://application:,,,/DeskBox;component/Assets/AppIcons/{fileName}",
                UriKind.Absolute);
            image.EndInit();
            image.Freeze();

            Cache[kind] = image;
            return image;
        }
    }

    public static string GetAssetUri(PixelIconKind kind)
    {
        return $"/DeskBox;component/Assets/AppIcons/{FileNameFor(kind)}";
    }

    private static string FileNameFor(PixelIconKind kind)
    {
        return kind switch
        {
            PixelIconKind.Calculator => "calculator.png",
            PixelIconKind.Settings => "settings.png",
            PixelIconKind.Edge => "edge.png",
            PixelIconKind.RecycleBin => "recyclebin.png",
            PixelIconKind.Text => "text.png",
            PixelIconKind.Image => "image.png",
            PixelIconKind.Terminal => "terminal.png",
            PixelIconKind.TaskManager => "taskmgr.png",
            PixelIconKind.ControlPanel => "controlpanel.png",
            PixelIconKind.Services => "services.png",
            PixelIconKind.DeviceManager => "devicemanager.png",
            PixelIconKind.DiskManagement => "diskmgmt.png",
            PixelIconKind.SnippingTool => "snippingtool.png",
            _ => "explorer.png",
        };
    }

    private static string SafeFileName(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFileName(path);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}
