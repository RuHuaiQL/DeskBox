namespace DeskBox.Models;

public sealed class LibraryDocument
{
    public int SchemaVersion { get; set; } = 1;
    public List<CategoryRecord> Categories { get; set; } = new();
    public List<ItemRecord> Items { get; set; } = new();
}

public sealed class CategoryRecord
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public int Order { get; set; }
}

public sealed class ItemRecord
{
    public string Id { get; set; } = "";
    public string CategoryId { get; set; } = "";
    public string DisplayName { get; set; } = "";

    /// <summary>相对 data 目录的存储路径；引用类条目为空。</summary>
    public string StoredFile { get; set; } = "";

    /// <summary>shortcut / url / exe / folder</summary>
    public string Kind { get; set; } = "shortcut";

    public string OriginalDesktopPath { get; set; } = "";
    public string OriginalFileName { get; set; } = "";
    public string? TargetPath { get; set; }

    /// <summary>相对 data 目录的图标缓存 PNG。</summary>
    public string? IconFile { get; set; }

    public bool IsMissing { get; set; }
    public DateTime AddedUtc { get; set; } = DateTime.UtcNow;
    public int Order { get; set; }
}

public sealed class JournalEntry
{
    public string Source { get; set; } = "";
    public string Dest { get; set; } = "";
    public ItemRecord? Item { get; set; }
}
