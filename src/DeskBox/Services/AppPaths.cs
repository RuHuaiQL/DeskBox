using System.IO;

namespace DeskBox.Services;

public static class AppPaths
{
    /// <summary>优先便携目录（exe 同级 data），不可写时回退到用户目录。</summary>
    public static string DataDirectory { get; } = ResolveDataDirectory();

    public static string FilesDirectory => Path.Combine(DataDirectory, "files");

    public static string IconCacheDirectory => Path.Combine(DataDirectory, "cache", "icons");

    public static string DesktopDirectory =>
        Environment.GetFolderPath(Environment.SpecialFolder.Desktop);

    public static string PublicDesktopDirectory =>
        Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);

    private static string ResolveDataDirectory()
    {
        var portable = Path.Combine(AppContext.BaseDirectory, "data");
        try
        {
            Directory.CreateDirectory(portable);
            var probe = Path.Combine(portable, ".write-probe");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return portable;
        }
        catch (Exception)
        {
            var fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DeskBox");
            Directory.CreateDirectory(fallback);
            return fallback;
        }
    }
}
