using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using DeskBox.Interop;

namespace DeskBox.Services;

/// <summary>
/// 从 Shell 提取 96px 图标并缓存为 PNG。缓存键包含路径、大小与修改时间。
/// 需要在 STA 线程调用（导入流程运行在 WPF UI 线程）。
/// </summary>
public sealed class IconCacheService
{
    private const int IconSize = 96;

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".ico", ".bmp", ".jpg", ".jpeg", ".gif", ".tif", ".tiff",
    };

    private readonly string _dataDirectory;
    private readonly string _cacheRoot;

    public IconCacheService(string dataDirectory)
    {
        _dataDirectory = dataDirectory;
        _cacheRoot = Path.Combine(dataDirectory, "cache", "icons");
        Directory.CreateDirectory(_cacheRoot);
    }

    public string? EnsureIcon(string sourcePath, out string? error)
    {
        error = null;
        try
        {
            if (string.IsNullOrWhiteSpace(sourcePath) ||
                (!File.Exists(sourcePath) && !Directory.Exists(sourcePath)))
            {
                error = "源文件不存在";
                return null;
            }

            var key = ComputeKey(sourcePath);
            var folder = Path.Combine(_cacheRoot, key[..2]);
            var pngPath = Path.Combine(folder, key + ".png");
            if (File.Exists(pngPath))
            {
                return Relative(pngPath);
            }

            var bitmap = ExtractBitmap(sourcePath);
            if (bitmap is null)
            {
                error = "图标提取失败";
                return null;
            }

            Directory.CreateDirectory(folder);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            var temp = pngPath + ".tmp";
            using (var stream = File.Create(temp))
            {
                encoder.Save(stream);
            }

            if (File.Exists(pngPath))
            {
                File.Delete(pngPath);
            }
            File.Move(temp, pngPath);
            return Relative(pngPath);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// 把用户选择的图片存成 96px PNG；.exe / .lnk 等仍走 Shell 图标提取。
    /// 每次更换使用新文件名，避免 WPF 图像缓存复用旧内容。
    /// </summary>
    public string? StoreCustomIcon(string itemId, string sourcePath, out string? error)
    {
        error = null;
        if (!ImageExtensions.Contains(Path.GetExtension(sourcePath)))
        {
            return EnsureIcon(sourcePath, out error);
        }

        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = IconSize;
            image.UriSource = new Uri(sourcePath, UriKind.Absolute);
            image.EndInit();
            image.Freeze();

            var folder = Path.Combine(_cacheRoot, "custom");
            Directory.CreateDirectory(folder);

            foreach (var old in Directory.EnumerateFiles(folder, itemId + "_*.png"))
            {
                try { File.Delete(old); } catch (Exception) { /* 忽略旧文件清理失败 */ }
            }

            var pngPath = Path.Combine(
                folder,
                $"{itemId}_{DateTime.UtcNow.Ticks}.png");
            var temp = pngPath + ".tmp";
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(temp))
            {
                encoder.Save(stream);
            }

            File.Move(temp, pngPath);
            return Relative(pngPath);
        }
        catch (Exception ex)
        {
            // 无法解码的图片退回 Shell 提取。
            var fallback = EnsureIcon(sourcePath, out var shellError);
            if (fallback is null)
            {
                error = shellError ?? ex.Message;
            }

            return fallback;
        }
    }

    /// <summary>
    /// 清理图标缓存：删除没有条目引用的自定义图标、过期的自动提取图标，
    /// 并给未被引用的缓存设一个数量上限。启动时调用一次。
    /// </summary>
    public void Prune(
        IEnumerable<string?> referencedRelativePaths,
        int maxUnreferenced = 300,
        int maxAgeDays = 30)
    {
        try
        {
            var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in referencedRelativePaths)
            {
                if (!string.IsNullOrWhiteSpace(path))
                {
                    referenced.Add(path.Replace('\\', '/'));
                }
            }

            var cutoff = DateTime.UtcNow.AddDays(-maxAgeDays);
            var unreferenced = new List<FileInfo>();

            foreach (var file in Directory.EnumerateFiles(_cacheRoot, "*.png", SearchOption.AllDirectories))
            {
                var relative = Relative(file).Replace('\\', '/');
                if (referenced.Contains(relative))
                {
                    continue;
                }

                if (relative.StartsWith("cache/icons/custom/", StringComparison.OrdinalIgnoreCase))
                {
                    // 自定义图标与条目一一对应；没有条目引用就是孤儿。
                    TryDelete(file);
                    continue;
                }

                try
                {
                    unreferenced.Add(new FileInfo(file));
                }
                catch (Exception)
                {
                    // 单个文件读取失败时跳过。
                }
            }

            unreferenced.Sort((a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            for (var i = 0; i < unreferenced.Count; i++)
            {
                if (i >= maxUnreferenced || unreferenced[i].LastWriteTimeUtc < cutoff)
                {
                    TryDelete(unreferenced[i].FullName);
                }
            }
        }
        catch (Exception)
        {
            // 缓存清理失败不影响启动。
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
            // 文件被占用时下次再清。
        }
    }

    public BitmapImage? LoadIcon(string? relativePath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(relativePath))
            {
                return null;
            }

            var fullPath = Path.Combine(
                _dataDirectory,
                relativePath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(fullPath))
            {
                return null;
            }

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = IconSize;
            image.UriSource = new Uri(fullPath, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private string Relative(string path)
        => Path.GetRelativePath(_dataDirectory, path).Replace('\\', '/');

    private static string ComputeKey(string path)
    {
        string stamp;
        if (Directory.Exists(path))
        {
            stamp = "dir";
        }
        else
        {
            var info = new FileInfo(path);
            stamp = $"{info.Length}:{info.LastWriteTimeUtc.Ticks}";
        }

        var input = $"{Path.GetFullPath(path).ToLowerInvariant()}|{stamp}|v1";
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static BitmapSource? ExtractBitmap(string path)
    {
        try
        {
            var iid = typeof(ShellIconInterop.IShellItemImageFactory).GUID;
            ShellIconInterop.SHCreateItemFromParsingName(
                path, IntPtr.Zero, iid, out var factory);
            try
            {
                var size = new ShellIconInterop.SIZE { cx = IconSize, cy = IconSize };
                var hr = factory.GetImage(
                    size,
                    ShellIconInterop.SIIGBF_ICONONLY | ShellIconInterop.SIIGBF_BIGGERSIZEOK,
                    out var hBitmap);
                if (hr == 0 && hBitmap != IntPtr.Zero)
                {
                    try
                    {
                        var source = Imaging.CreateBitmapSourceFromHBitmap(
                            hBitmap,
                            IntPtr.Zero,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromWidthAndHeight(IconSize, IconSize));
                        source.Freeze();
                        return source;
                    }
                    finally
                    {
                        ShellIconInterop.DeleteObject(hBitmap);
                    }
                }
            }
            finally
            {
                if (Marshal.IsComObject(factory))
                {
                    Marshal.ReleaseComObject(factory);
                }
            }
        }
        catch (Exception)
        {
            // 回退到 SHGetFileInfo。
        }

        try
        {
            var info = new ShellIconInterop.SHFILEINFO();
            var result = ShellIconInterop.SHGetFileInfo(
                path,
                0,
                ref info,
                Marshal.SizeOf<ShellIconInterop.SHFILEINFO>(),
                ShellIconInterop.SHGFI_ICON | ShellIconInterop.SHGFI_LARGEICON);

            if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                ShellIconInterop.DestroyIcon(info.hIcon);
            }
        }
        catch (Exception)
        {
            return null;
        }
    }
}
