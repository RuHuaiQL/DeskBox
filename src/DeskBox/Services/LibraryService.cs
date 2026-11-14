using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using DeskBox.Models;

namespace DeskBox.Services;

public readonly record struct ImportOutcome(bool Success, string Message, ItemRecord? Item);

public readonly record struct SystemToolSeedResult(
    bool CategoryCreated,
    int ItemsAdded,
    string CategoryId);

/// <summary>
/// 快捷方式库：分类与条目元数据、文件移动/还原/回收站、图标缓存、崩溃日志恢复。
/// 所有公开方法都应在 UI 线程调用（图标提取需要 STA）。
/// </summary>
public sealed class LibraryService
{
    private const int ShcneUpdateDir = 0x00001000;
    private const uint ShcnfPathW = 0x0005;
    private const uint FoDelete = 3;
    private const ushort FofSilent = 0x0004;
    private const ushort FofNoConfirmation = 0x0010;
    private const ushort FofAllowUndo = 0x0040;

    private readonly string _dataDirectory;
    private readonly string _restoreDirectory;
    private readonly string _libraryPath;
    private readonly string _backupPath;
    private readonly string _journalPath;
    private readonly IconCacheService _icons;
    private readonly Dictionary<string, string?> _urlTargets = new(StringComparer.OrdinalIgnoreCase);
    private LibraryDocument _document;

    public event EventHandler? Changed;

    public LibraryService(string dataDirectory, string? restoreDesktopDirectory = null)
    {
        _dataDirectory = dataDirectory;
        _restoreDirectory = string.IsNullOrWhiteSpace(restoreDesktopDirectory)
            ? AppPaths.DesktopDirectory
            : restoreDesktopDirectory;
        Directory.CreateDirectory(dataDirectory);
        Directory.CreateDirectory(Path.Combine(dataDirectory, "files"));

        _libraryPath = Path.Combine(dataDirectory, "library.json");
        _backupPath = _libraryPath + ".bak";
        _journalPath = Path.Combine(dataDirectory, "journal.json");
        _icons = new IconCacheService(dataDirectory);

        _document = Load();
        EnsureDefaultCategories();
        RecoverJournal();
        Reconcile();
        SaveDocument();

        // 启动时清理孤儿/过期图标缓存，避免长期使用后体积无限增长。
        _icons.Prune(_document.Items.Select(i => i.IconFile));
    }

    public IReadOnlyList<CategoryRecord> Categories =>
        _document.Categories.OrderBy(c => c.Order).ThenBy(c => c.Name).ToList();

    public IReadOnlyList<ItemRecord> AllItems =>
        _document.Items.OrderBy(i => i.Order).ThenBy(i => i.DisplayName).ToList();

    public IReadOnlyList<ItemRecord> GetItems(string categoryId) =>
        _document.Items
            .Where(i => string.Equals(i.CategoryId, categoryId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => i.Order)
            .ThenBy(i => i.DisplayName)
            .ToList();

    public CategoryRecord? GetDefaultCategory() =>
        _document.Categories.FirstOrDefault(c => c.Id == "c_common")
        ?? _document.Categories.OrderBy(c => c.Order).FirstOrDefault();

    public string? GetIconPath(ItemRecord item)
    {
        if (string.IsNullOrWhiteSpace(item.IconFile))
        {
            return null;
        }

        var full = Path.Combine(
            _dataDirectory,
            item.IconFile.Replace('/', Path.DirectorySeparatorChar));
        return File.Exists(full) ? full : null;
    }

    public System.Windows.Media.Imaging.BitmapImage? GetIcon(ItemRecord item)
    {
        // 用户手动选择的图标永远优先。
        if (AppIconMapService.IsCustomIcon(item))
        {
            var custom = _icons.LoadIcon(item.IconFile);
            if (custom is not null)
            {
                return custom;
            }
        }

        // QQ / 哔哩哔哩 / 微信 / 抖音 / 网易云音乐使用品牌默认图标。
        if (AppIconMapService.TryGetBrandIcon(item, out var brandIcon))
        {
            return brandIcon;
        }

        // 常见程序/文件类型显示内置像素图标，覆盖旧缓存里的系统图标。
        // .url 需要先读出真实协议：只有 http/https 网页才用 Edge 图标，
        // steam:// 等应用协议的条目保留自己的图标。
        var urlTarget = string.Equals(item.Kind, "url", StringComparison.OrdinalIgnoreCase)
            ? GetUrlTarget(item)
            : null;
        if (AppIconMapService.TryGetIcon(item, urlTarget, out var pixelIcon))
        {
            return pixelIcon;
        }

        var image = _icons.LoadIcon(item.IconFile);
        if (image is not null)
        {
            return image;
        }

        var source = GetLaunchPath(item);
        if (source is null)
        {
            return null;
        }

        var relative = _icons.EnsureIcon(source, out _);
        if (relative is null)
        {
            return null;
        }

        item.IconFile = relative;
        SaveDocument();
        return _icons.LoadIcon(relative);
    }

    /// <summary>读取 .url 文件中的 URL（带缓存）；失败返回 null。</summary>
    private string? GetUrlTarget(ItemRecord item)
    {
        lock (_urlTargets)
        {
            if (_urlTargets.TryGetValue(item.Id, out var cached))
            {
                return cached;
            }
        }

        string? urlFile = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(item.StoredFile))
            {
                urlFile = Path.Combine(
                    _dataDirectory,
                    item.StoredFile.Replace('/', Path.DirectorySeparatorChar));
            }
            else if (!string.IsNullOrWhiteSpace(item.TargetPath) &&
                     item.TargetPath.EndsWith(".url", StringComparison.OrdinalIgnoreCase) &&
                     File.Exists(item.TargetPath))
            {
                // 引用型 .url：原文件就留在用户自己的位置。
                urlFile = item.TargetPath;
            }
        }
        catch (Exception)
        {
            urlFile = null;
        }

        string? target = null;
        try
        {
            if (urlFile is not null && File.Exists(urlFile))
            {
                foreach (var line in File.ReadLines(urlFile))
                {
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                    {
                        target = trimmed[4..].Trim().Trim('"');
                        break;
                    }
                }
            }
        }
        catch (Exception)
        {
            target = null;
        }

        lock (_urlTargets)
        {
            _urlTargets[item.Id] = target;
        }

        return target;
    }

    /// <summary>任意文件/文件夹只建立引用，不移动、不复制原文件。</summary>
    public ImportOutcome ImportReference(string path, string? categoryId = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return new ImportOutcome(false, "路径为空", null);
        }

        try
        {
            if (Directory.Exists(path))
            {
                var folderName = new DirectoryInfo(path).Name;
                return Import(new DesktopCandidate(
                    path, folderName, "folder", "文件夹", "拖入", true),
                    categoryId, referenceOnly: true);
            }

            if (!File.Exists(path))
            {
                return new ImportOutcome(false, "文件不存在", null);
            }

            var extension = FileKindCatalog.SafeExtension(path);
            var kind = FileKindCatalog.KindForPath(path);
            var typeLabel = FileKindCatalog.DisplayLabel(kind, extension);

            return Import(new DesktopCandidate(
                path,
                Path.GetFileNameWithoutExtension(path),
                kind,
                typeLabel,
                "拖入",
                false), categoryId, referenceOnly: true);
        }
        catch (Exception ex)
        {
            return new ImportOutcome(false, ex.Message, null);
        }
    }

    public ImportOutcome ImportPath(string path, string? categoryId = null) =>
        ImportReference(path, categoryId);

    public ImportOutcome Import(
        DesktopCandidate candidate,
        string? categoryId = null,
        bool referenceOnly = false)
    {
        var category = ResolveCategory(categoryId);
        if (category is null)
        {
            return new ImportOutcome(false, "没有可用分类", null);
        }

        if (IsDuplicatePath(candidate.Path))
        {
            return new ImportOutcome(false, "已经在收纳库中", null);
        }

        var item = new ItemRecord
        {
            Id = Guid.NewGuid().ToString("N"),
            CategoryId = category.Id,
            DisplayName = candidate.Name,
            Kind = candidate.Kind,
            OriginalDesktopPath = candidate.Path,
            OriginalFileName = Path.GetFileName(candidate.Path),
            AddedUtc = DateTime.UtcNow,
            Order = NextOrder(category.Id),
        };

        var moved = false;
        string? iconSource = candidate.Path;

        try
        {
            string? absoluteTarget = null;
            if (!referenceOnly && candidate.Kind is "shortcut")
            {
                absoluteTarget = ShortcutService.ResolveTarget(candidate.Path);
            }

            if (!referenceOnly && candidate.Kind is "shortcut" or "url")
            {
                var relativeFolder = Path.Combine("files", category.Id);
                var folder = Path.Combine(_dataDirectory, relativeFolder);
                Directory.CreateDirectory(folder);

                var storedName = $"{item.Id}_{SanitizeFileName(item.OriginalFileName)}";
                var destination = Path.Combine(folder, storedName);

                item.StoredFile = Path.Combine(relativeFolder, storedName).Replace('\\', '/');
                item.TargetPath = absoluteTarget;

                WriteJournal(new JournalEntry
                {
                    Source = candidate.Path,
                    Dest = destination,
                    Item = item,
                });

                MoveFile(candidate.Path, destination);
                moved = true;

                if (candidate.Kind == "shortcut" &&
                    !string.IsNullOrWhiteSpace(absoluteTarget))
                {
                    ShortcutService.SetAbsoluteTarget(destination, absoluteTarget);
                }

                iconSource = destination;
            }
            else
            {
                // 程序、文件夹、任意文件，以及“只引用”的快捷方式/网址：
                // 只记录原路径，不移动/复制用户文件。
                item.StoredFile = string.Empty;
                item.TargetPath = candidate.Path;
                if (candidate.Kind is "shortcut" or "url")
                {
                    item.OriginalDesktopPath = candidate.Path;
                }
            }

            item.IconFile = _icons.EnsureIcon(iconSource, out _);
            _document.Items.Add(item);
            SaveDocument();
            DeleteJournal();
            Changed?.Invoke(this, EventArgs.Empty);

            return new ImportOutcome(true, "已收纳", item);
        }
        catch (Exception ex)
        {
            if (!moved)
            {
                DeleteJournal();
            }

            Debug.WriteLine($"[DeskBox] 收纳失败 {candidate.Path}: {ex}");
            return new ImportOutcome(false, ex.Message, null);
        }
    }

    /// <summary>
    /// 一次性补加「系统工具」分类与默认工具。幂等：
    /// 已有同名用户分类时不注入；已有分类时只补齐缺失工具。
    /// </summary>
    public SystemToolSeedResult SeedSystemTools(IReadOnlyList<SystemToolDefinition> tools)
    {
        var category = _document.Categories.FirstOrDefault(c =>
            string.Equals(c.Id, SystemToolCatalog.CategoryId, StringComparison.OrdinalIgnoreCase));

        if (category is null)
        {
            var named = _document.Categories.FirstOrDefault(c =>
                string.Equals(c.Name, SystemToolCatalog.CategoryName,
                    StringComparison.CurrentCultureIgnoreCase));
            if (named is not null)
            {
                return new SystemToolSeedResult(false, 0, named.Id);
            }
        }

        var created = false;
        if (category is null)
        {
            category = new CategoryRecord
            {
                Id = SystemToolCatalog.CategoryId,
                Name = SystemToolCatalog.CategoryName,
                Order = _document.Categories.Select(c => c.Order).DefaultIfEmpty(-1).Max() + 1,
            };
            _document.Categories.Add(category);
            created = true;
        }

        // 同分类内按目标路径去重；全局按稳定 Id 去重，避免用户把工具移到别的分类后又被补回。
        var existingTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _document.Items.Where(i =>
                     string.Equals(i.CategoryId, category.Id, StringComparison.OrdinalIgnoreCase)))
        {
            var key = NormalizePathKey(item.TargetPath);
            if (key.Length > 0)
            {
                existingTargets.Add(key);
            }
        }

        var existingIds = new HashSet<string>(
            _document.Items.Select(i => i.Id), StringComparer.OrdinalIgnoreCase);

        var added = 0;
        foreach (var tool in tools)
        {
            if (!File.Exists(tool.TargetPath) || existingIds.Contains(tool.Id))
            {
                continue;
            }

            var key = NormalizePathKey(tool.TargetPath);
            if (key.Length == 0 || existingTargets.Contains(key))
            {
                continue;
            }

            _document.Items.Add(new ItemRecord
            {
                Id = tool.Id,
                CategoryId = category.Id,
                DisplayName = tool.DisplayName,
                StoredFile = string.Empty,
                Kind = tool.Kind,
                OriginalDesktopPath = tool.TargetPath,
                OriginalFileName = Path.GetFileName(tool.TargetPath),
                TargetPath = tool.TargetPath,
                IconFile = null,
                AddedUtc = DateTime.UtcNow,
                Order = NextOrder(category.Id),
            });

            existingIds.Add(tool.Id);
            existingTargets.Add(key);
            added++;
        }

        if (created || added > 0)
        {
            SaveDocument();
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return new SystemToolSeedResult(created, added, category.Id);
    }

    private bool IsDuplicatePath(string path)
    {
        var key = NormalizePathKey(path);
        if (key.Length == 0)
        {
            return false;
        }

        foreach (var item in _document.Items)
        {
            if (string.Equals(
                    NormalizePathKey(item.OriginalDesktopPath), key,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            // 引用条目按实际目标判重；移动入库的快捷方式仍以 OriginalDesktopPath 为准。
            if (string.IsNullOrEmpty(item.StoredFile) &&
                string.Equals(
                    NormalizePathKey(item.TargetPath), key,
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizePathKey(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch (Exception)
        {
            return path.Trim();
        }
    }

    public CategoryRecord? CreateCategory(string? name, out string detail)
    {
        var value = NormalizeName(name, "新分类", 24);
        if (value.Length == 0)
        {
            detail = "分类名不能为空";
            return null;
        }

        value = UniqueCategoryName(value);
        var category = new CategoryRecord
        {
            Id = "c_" + Guid.NewGuid().ToString("N")[..10],
            Name = value,
            Order = _document.Categories.Select(c => c.Order).DefaultIfEmpty(-1).Max() + 1,
        };

        _document.Categories.Add(category);
        SaveDocument();
        Changed?.Invoke(this, EventArgs.Empty);
        detail = value;
        return category;
    }

    public bool RenameCategory(string categoryId, string? name, out string detail)
    {
        var category = _document.Categories.FirstOrDefault(c =>
            string.Equals(c.Id, categoryId, StringComparison.OrdinalIgnoreCase));
        if (category is null)
        {
            detail = "分类不存在";
            return false;
        }

        var value = NormalizeName(name, string.Empty, 24);
        if (value.Length == 0)
        {
            detail = "分类名不能为空";
            return false;
        }

        if (_document.Categories.Any(c =>
                !string.Equals(c.Id, category.Id, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(c.Name, value, StringComparison.CurrentCultureIgnoreCase)))
        {
            detail = "已有同名分类";
            return false;
        }

        if (string.Equals(category.Name, value, StringComparison.Ordinal))
        {
            detail = value;
            return true;
        }

        category.Name = value;
        SaveDocument();
        Changed?.Invoke(this, EventArgs.Empty);
        detail = value;
        return true;
    }

    /// <summary>调整分类顺序；targetIndex 是移除该分类后的插入位置。</summary>
    public bool MoveCategory(string categoryId, int targetIndex, out string detail)
    {
        var ordered = Categories.ToList();
        var category = ordered.FirstOrDefault(c =>
            string.Equals(c.Id, categoryId, StringComparison.OrdinalIgnoreCase));
        if (category is null)
        {
            detail = "分类不存在";
            return false;
        }

        ordered.Remove(category);
        var index = Math.Clamp(targetIndex, 0, ordered.Count);
        ordered.Insert(index, category);

        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].Order = i;
        }

        SaveDocument();
        Changed?.Invoke(this, EventArgs.Empty);
        detail = category.Name;
        return true;
    }

    public bool DeleteCategory(string categoryId, out string detail)
    {
        var category = _document.Categories.FirstOrDefault(c =>
            string.Equals(c.Id, categoryId, StringComparison.OrdinalIgnoreCase));
        if (category is null)
        {
            detail = "分类不存在";
            return false;
        }

        if (_document.Categories.Count <= 1)
        {
            detail = "至少保留一个分类";
            return false;
        }

        var fallback = _document.Categories
            .Where(c => !string.Equals(c.Id, category.Id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.Order)
            .First();

        var moved = 0;
        var affected = _document.Items
            .Where(i => string.Equals(i.CategoryId, category.Id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => i.Order)
            .ToList();

        foreach (var item in affected)
        {
            if (MoveItemCore(item, fallback.Id, int.MaxValue, out var error))
            {
                moved++;
            }
            else
            {
                detail = $"「{item.DisplayName}」移动失败：{error}";
                return false;
            }
        }

        _document.Categories.Remove(category);
        SaveDocument();
        Changed?.Invoke(this, EventArgs.Empty);

        detail = moved > 0
            ? $"分类已删除，{moved} 个项目移到「{fallback.Name}」"
            : "分类已删除";
        return true;
    }

    public bool RenameItem(ItemRecord item, string? name, out string detail)
    {
        var value = NormalizeName(name, string.Empty, 40);
        if (value.Length == 0)
        {
            detail = "名称不能为空";
            return false;
        }

        if (string.Equals(item.DisplayName, value, StringComparison.Ordinal))
        {
            detail = value;
            return true;
        }

        item.DisplayName = value;
        SaveDocument();
        Changed?.Invoke(this, EventArgs.Empty);
        detail = value;
        return true;
    }

    /// <summary>
    /// 移动条目到目标分类（可同时调整顺序）。
    /// targetIndex 是目标分类内“移除该条目后”的插入位置。
    /// </summary>
    public bool MoveItem(ItemRecord item, string targetCategoryId, int targetIndex, out string detail)
    {
        if (_document.Items.All(i => !ReferenceEquals(i, item)))
        {
            detail = "条目不存在";
            return false;
        }

        return MoveItemCore(item, targetCategoryId, targetIndex, out detail);
    }

    public bool SetCustomIcon(ItemRecord item, string? sourcePath, out string detail)
    {
        string? relative;
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            var launch = GetLaunchPath(item);
            if (launch is null)
            {
                detail = "找不到可提取图标的文件";
                return false;
            }

            relative = _icons.EnsureIcon(launch, out var error);
            if (relative is null)
            {
                detail = error ?? "图标提取失败";
                return false;
            }
        }
        else
        {
            if (!File.Exists(sourcePath) && !Directory.Exists(sourcePath))
            {
                detail = "所选文件不存在";
                return false;
            }

            relative = _icons.StoreCustomIcon(item.Id, sourcePath, out var error);
            if (relative is null)
            {
                detail = error ?? "图标读取失败";
                return false;
            }
        }

        item.IconFile = relative;
        SaveDocument();
        Changed?.Invoke(this, EventArgs.Empty);
        detail = "图标已更新";
        return true;
    }

    public bool Restore(ItemRecord item, out string detail)
    {
        if (string.IsNullOrWhiteSpace(item.StoredFile))
        {
            RemoveItem(item);
            detail = "引用已从列表移除";
            return true;
        }

        var stored = GetStoredPath(item);
        if (!File.Exists(stored))
        {
            detail = "收纳文件不存在";
            return false;
        }

        try
        {
            var desktop = _restoreDirectory;
            Directory.CreateDirectory(desktop);

            var fileName = string.IsNullOrWhiteSpace(item.OriginalFileName)
                ? Path.GetFileName(stored[(stored.IndexOf('_') + 1)..])
                : item.OriginalFileName;
            var destination = UniquePath(Path.Combine(desktop, fileName));

            MoveFile(stored, destination);
            NotifyExplorerDirectory(desktop);
            RemoveItem(item);
            detail = destination;
            return true;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
    }

    public bool Delete(ItemRecord item, out string detail)
    {
        if (string.IsNullOrWhiteSpace(item.StoredFile))
        {
            RemoveItem(item);
            detail = "引用已从列表移除";
            return true;
        }

        var stored = GetStoredPath(item);
        if (!File.Exists(stored))
        {
            RemoveItem(item);
            detail = "文件已不存在，条目已移除";
            return true;
        }

        try
        {
            if (!RecycleFile(stored))
            {
                detail = "移入回收站失败";
                return false;
            }

            RemoveItem(item);
            detail = "已移入回收站";
            return true;
        }
        catch (Exception ex)
        {
            detail = ex.Message;
            return false;
        }
    }

    public bool Launch(ItemRecord item, out string error)
    {
        error = string.Empty;
        var path = GetLaunchPath(item);
        if (path is null)
        {
            MarkMissing(item);
            error = "文件已丢失";
            return false;
        }

        try
        {
            var isDirectory = Directory.Exists(path);
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
                WorkingDirectory = isDirectory ? path : Path.GetDirectoryName(path) ?? string.Empty,
            });
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "已取消管理员授权";
            return false;
        }
        catch (Exception ex)
        {
            // SystemSettings.exe 在部分系统上不能直接启动，回退到 ms-settings: 协议。
            if (string.Equals(
                    Path.GetFileName(path), "SystemSettings.exe",
                    StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "ms-settings:",
                        UseShellExecute = true,
                    });
                    return true;
                }
                catch (Exception)
                {
                    // 继续返回原始错误。
                }
            }

            error = ex.Message;
            return false;
        }
    }

    public bool OpenLocation(ItemRecord item, out string error)
    {
        error = string.Empty;
        var path = GetLocationPath(item);
        if (path is null)
        {
            error = "文件已丢失";
            return false;
        }

        try
        {
            var arguments = Directory.Exists(path)
                ? $"\"{path}\""
                : $"/select,\"{path}\"";
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = arguments,
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    public void RefreshMissingStates()
    {
        var changed = UpdateMissingStates();
        if (changed)
        {
            SaveDocument();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public string? GetStoredPath(ItemRecord item)
    {
        if (string.IsNullOrWhiteSpace(item.StoredFile))
        {
            return null;
        }

        return Path.Combine(
            _dataDirectory,
            item.StoredFile.Replace('/', Path.DirectorySeparatorChar));
    }

    /// <summary>打开发送位置时优先使用快捷方式指向的目标，而不是库内的 .lnk 文件。</summary>
    public string? GetLocationPath(ItemRecord item)
    {
        if (!string.IsNullOrWhiteSpace(item.TargetPath) &&
            (File.Exists(item.TargetPath) || Directory.Exists(item.TargetPath)))
        {
            return item.TargetPath;
        }

        return GetLaunchPath(item);
    }

    public string? GetLaunchPath(ItemRecord item)
    {
        var stored = GetStoredPath(item);
        if (stored is not null && (File.Exists(stored) || Directory.Exists(stored)))
        {
            return stored;
        }

        if (!string.IsNullOrWhiteSpace(item.TargetPath) &&
            (File.Exists(item.TargetPath) || Directory.Exists(item.TargetPath)))
        {
            return item.TargetPath;
        }

        return null;
    }

    private bool MoveItemCore(ItemRecord item, string targetCategoryId, int targetIndex, out string detail)
    {
        var target = _document.Categories.FirstOrDefault(c =>
            string.Equals(c.Id, targetCategoryId, StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            detail = "目标分类不存在";
            return false;
        }

        var oldCategoryId = item.CategoryId;
        var oldStoredFile = item.StoredFile;
        var stored = GetStoredPath(item);
        var movedFile = false;

        if (!string.IsNullOrWhiteSpace(item.StoredFile) &&
            stored is not null &&
            File.Exists(stored))
        {
            var relativeFolder = Path.Combine("files", target.Id);
            var folder = Path.Combine(_dataDirectory, relativeFolder);
            var destination = Path.Combine(folder, Path.GetFileName(stored));

            if (!string.Equals(stored, destination, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    if (File.Exists(destination))
                    {
                        destination = UniquePath(destination);
                    }

                    item.CategoryId = target.Id;
                    item.StoredFile = Path
                        .Combine(relativeFolder, Path.GetFileName(destination))
                        .Replace('\\', '/');

                    WriteJournal(new JournalEntry
                    {
                        Source = stored,
                        Dest = destination,
                        Item = item,
                    });

                    MoveFile(stored, destination);
                    movedFile = true;
                }
                catch (Exception ex)
                {
                    item.CategoryId = oldCategoryId;
                    item.StoredFile = oldStoredFile;
                    DeleteJournal();
                    detail = ex.Message;
                    return false;
                }
            }
        }

        item.CategoryId = target.Id;
        ReorderItem(item, target.Id, targetIndex);
        SaveDocument();
        DeleteJournal();
        Changed?.Invoke(this, EventArgs.Empty);

        detail = movedFile
            ? $"已移动到「{target.Name}」"
            : $"已移动到「{target.Name}」";
        return true;
    }

    private void ReorderItem(ItemRecord item, string categoryId, int targetIndex)
    {
        var ordered = _document.Items
            .Where(i => !ReferenceEquals(i, item) &&
                        string.Equals(i.CategoryId, categoryId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(i => i.Order)
            .ThenBy(i => i.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var index = Math.Clamp(targetIndex, 0, ordered.Count);
        ordered.Insert(index, item);

        for (var i = 0; i < ordered.Count; i++)
        {
            ordered[i].Order = i;
        }
    }

    private static string NormalizeName(string? name, string fallback, int maxLength)
    {
        var value = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
        value = value.Replace('\r', ' ').Replace('\n', ' ');
        if (value.Length > maxLength)
        {
            value = value[..maxLength].TrimEnd();
        }

        return value;
    }

    private string UniqueCategoryName(string name)
    {
        if (_document.Categories.All(c =>
                !string.Equals(c.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            return name;
        }

        for (var i = 2; i < 1000; i++)
        {
            var candidate = $"{name} {i}";
            if (_document.Categories.All(c =>
                    !string.Equals(c.Name, candidate, StringComparison.CurrentCultureIgnoreCase)))
            {
                return candidate;
            }
        }

        return name;
    }

    private CategoryRecord? ResolveCategory(string? categoryId)
    {
        if (!string.IsNullOrWhiteSpace(categoryId))
        {
            var match = _document.Categories.FirstOrDefault(c =>
                string.Equals(c.Id, categoryId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        return GetDefaultCategory();
    }

    private int NextOrder(string categoryId)
    {
        var items = _document.Items.Where(i =>
            string.Equals(i.CategoryId, categoryId, StringComparison.OrdinalIgnoreCase));
        return items.Select(i => i.Order).DefaultIfEmpty(-1).Max() + 1;
    }

    private LibraryDocument Load()
    {
        foreach (var candidate in new[] { _libraryPath, _backupPath })
        {
            try
            {
                if (!File.Exists(candidate))
                {
                    continue;
                }

                var json = File.ReadAllText(candidate);
                var document = JsonSerializer.Deserialize(json, AppJsonContext.Default.LibraryDocument);
                if (document is not null)
                {
                    document.Categories ??= new List<CategoryRecord>();
                    document.Items ??= new List<ItemRecord>();
                    return document;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DeskBox] 读取库失败 {candidate}: {ex.Message}");
            }
        }

        return new LibraryDocument();
    }

    private void EnsureDefaultCategories()
    {
        if (_document.Categories.Count > 0)
        {
            return;
        }

        _document.Categories = new List<CategoryRecord>
        {
            new() { Id = "c_common", Name = "常用", Order = 0 },
            new() { Id = "c_tools", Name = "工具", Order = 1 },
            new() { Id = "c_games", Name = "游戏", Order = 2 },
        };
    }

    private void RecoverJournal()
    {
        if (!File.Exists(_journalPath))
        {
            return;
        }

        try
        {
            var json = File.ReadAllText(_journalPath);
            var entry = JsonSerializer.Deserialize(json, AppJsonContext.Default.JournalEntry);
            if (entry?.Item is { } item &&
                !string.IsNullOrWhiteSpace(entry.Dest) &&
                File.Exists(entry.Dest) &&
                !File.Exists(entry.Source))
            {
                var relative = Path.GetRelativePath(_dataDirectory, entry.Dest).Replace('\\', '/');
                var categoryValid = !string.IsNullOrWhiteSpace(item.CategoryId) &&
                                    _document.Categories.Any(c => c.Id == item.CategoryId);
                var existing = _document.Items.FirstOrDefault(i =>
                    string.Equals(i.Id, item.Id, StringComparison.OrdinalIgnoreCase));

                if (existing is not null)
                {
                    // 跨分类移动途中崩溃：文件已在新位置，元数据还没写盘。
                    existing.StoredFile = relative;
                    if (categoryValid)
                    {
                        existing.CategoryId = item.CategoryId;
                    }
                }
                else
                {
                    item.StoredFile = relative;
                    item.CategoryId = categoryValid
                        ? item.CategoryId
                        : GetDefaultCategory()?.Id ?? "c_common";
                    _document.Items.Add(item);
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DeskBox] 恢复日志失败: {ex.Message}");
        }

        try
        {
            File.Delete(_journalPath);
        }
        catch (Exception)
        {
            // 忽略。
        }
    }

    private void Reconcile()
    {
        UpdateMissingStates();

        var filesRoot = Path.Combine(_dataDirectory, "files");
        if (!Directory.Exists(filesRoot))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(filesRoot, "*", SearchOption.AllDirectories))
        {
            try
            {
                if (file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var relative = Path.GetRelativePath(_dataDirectory, file).Replace('\\', '/');
                if (_document.Items.Any(i =>
                        string.Equals(i.StoredFile, relative, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var categoryId = Path.GetFileName(Path.GetDirectoryName(file)) ?? "";
                var category = _document.Categories.FirstOrDefault(c =>
                                   string.Equals(c.Id, categoryId, StringComparison.OrdinalIgnoreCase))
                               ?? GetDefaultCategory();
                if (category is null)
                {
                    continue;
                }

                var storedName = Path.GetFileName(file);
                var underscore = storedName.IndexOf('_');
                var originalName = underscore >= 0 ? storedName[(underscore + 1)..] : storedName;
                var extension = Path.GetExtension(originalName).ToLowerInvariant();
                var kind = extension switch
                {
                    ".lnk" => "shortcut",
                    ".url" => "url",
                    ".exe" => "exe",
                    _ => "file",
                };

                var item = new ItemRecord
                {
                    Id = Guid.NewGuid().ToString("N"),
                    CategoryId = category.Id,
                    DisplayName = Path.GetFileNameWithoutExtension(originalName),
                    StoredFile = relative,
                    Kind = kind,
                    OriginalFileName = originalName,
                    TargetPath = kind == "shortcut" ? ShortcutService.ResolveTarget(file) : null,
                    AddedUtc = DateTime.UtcNow,
                    Order = NextOrder(category.Id),
                };
                item.IconFile = _icons.EnsureIcon(file, out _);
                _document.Items.Add(item);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DeskBox] 对账文件失败 {file}: {ex.Message}");
            }
        }
    }

    private bool UpdateMissingStates()
    {
        var changed = false;
        foreach (var item in _document.Items)
        {
            var exists = GetLaunchPath(item) is not null;
            if (item.IsMissing != !exists)
            {
                item.IsMissing = !exists;
                changed = true;
            }
        }

        return changed;
    }

    private void MarkMissing(ItemRecord item)
    {
        if (item.IsMissing)
        {
            return;
        }

        item.IsMissing = true;
        SaveDocument();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RemoveItem(ItemRecord item)
    {
        _document.Items.Remove(item);
        SaveDocument();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void SaveDocument()
    {
        try
        {
            var json = JsonSerializer.Serialize(_document, AppJsonContext.Default.LibraryDocument);
            var temp = _libraryPath + ".tmp";
            File.WriteAllText(temp, json);

            if (File.Exists(_libraryPath))
            {
                try
                {
                    File.Replace(temp, _libraryPath, _backupPath, ignoreMetadataErrors: true);
                }
                catch (Exception)
                {
                    File.Copy(temp, _libraryPath, overwrite: true);
                    File.Delete(temp);
                }
            }
            else
            {
                File.Move(temp, _libraryPath);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DeskBox] 保存库失败: {ex.Message}");
        }
    }

    private void WriteJournal(JournalEntry entry)
    {
        try
        {
            var json = JsonSerializer.Serialize(entry, AppJsonContext.Default.JournalEntry);
            File.WriteAllText(_journalPath, json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[DeskBox] 写日志失败: {ex.Message}");
        }
    }

    private void DeleteJournal()
    {
        try
        {
            if (File.Exists(_journalPath))
            {
                File.Delete(_journalPath);
            }
        }
        catch (Exception)
        {
            // 忽略。
        }
    }

    private static void MoveFile(string source, string destination)
    {
        try
        {
            File.Move(source, destination);
        }
        catch (IOException)
        {
            File.Copy(source, destination, overwrite: false);
            File.Delete(source);
        }
    }

    private static string SanitizeFileName(string fileName)
    {
        foreach (var invalid in Path.GetInvalidFileNameChars())
        {
            fileName = fileName.Replace(invalid, '_');
        }

        return string.IsNullOrWhiteSpace(fileName) ? "item" : fileName;
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            return path;
        }

        var directory = Path.GetDirectoryName(path) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);
        for (var i = 2; i < 1000; i++)
        {
            var candidate = Path.Combine(directory, $"{name} ({i}){extension}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(directory, $"{name} ({Guid.NewGuid():N}){extension}");
    }

    private static void NotifyExplorerDirectory(string directory)
    {
        var pointer = IntPtr.Zero;
        try
        {
            pointer = Marshal.StringToHGlobalUni(directory);
            SHChangeNotify(ShcneUpdateDir, ShcnfPathW, pointer, IntPtr.Zero);
        }
        catch (Exception)
        {
            // 非关键操作。
        }
        finally
        {
            if (pointer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(pointer);
            }
        }
    }

    private static bool RecycleFile(string path)
    {
        var operation = new SHFILEOPSTRUCT
        {
            hwnd = IntPtr.Zero,
            wFunc = FoDelete,
            pFrom = path + "\0",
            pTo = null,
            fFlags = FofAllowUndo | FofNoConfirmation | FofSilent,
            fAnyOperationsAborted = false,
            hNameMappings = IntPtr.Zero,
            lpszProgressTitle = null,
        };

        return SHFileOperation(ref operation) == 0 && !operation.fAnyOperationsAborted;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT fileOp);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(
        int eventId, uint flags, IntPtr item1, IntPtr item2);
}
