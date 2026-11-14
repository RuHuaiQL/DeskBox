using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using DeskBox.Models;

namespace DeskBox.Services;

public sealed class ConfigService
{
    private readonly string _path;
    private readonly string _backupPath;
    private readonly DispatcherTimer _saveTimer;

    public AppSettings Settings { get; private set; }

    public string FilePath => _path;

    public ConfigService()
    {
        _path = Path.Combine(AppPaths.DataDirectory, "settings.json");
        _backupPath = _path + ".bak";
        Settings = Load();

        _saveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(600),
        };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            SaveNow();
        };
    }

    private AppSettings Load()
    {
        foreach (var candidate in new[] { _path, _backupPath })
        {
            try
            {
                if (!File.Exists(candidate)) continue;
                var json = File.ReadAllText(candidate);
                var settings = JsonSerializer.Deserialize(json, AppJsonContext.Default.AppSettings);
                if (settings is not null)
                {
                    return settings;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DeskBox] 读取配置失败 {candidate}: {ex.Message}");
            }
        }

        return new AppSettings();
    }

    /// <summary>600ms 防抖保存。</summary>
    public void SaveLater()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        _saveTimer.Stop();

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var json = JsonSerializer.Serialize(Settings, AppJsonContext.Default.AppSettings);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);

            if (File.Exists(_path))
            {
                try
                {
                    File.Replace(temp, _path, _backupPath, ignoreMetadataErrors: true);
                }
                catch (Exception)
                {
                    File.Copy(temp, _path, overwrite: true);
                    File.Delete(temp);
                }
            }
            else
            {
                File.Move(temp, _path);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DeskBox] 保存配置失败: {ex.Message}");
        }
    }
}
