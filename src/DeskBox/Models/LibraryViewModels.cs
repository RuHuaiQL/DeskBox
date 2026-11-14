using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskBox.Services;

namespace DeskBox.Models;

public sealed class CategoryViewModel
{
    public string Id { get; }
    public string Name { get; }
    public int Count { get; }
    public string ToolTip { get; }

    public CategoryViewModel(CategoryRecord record, int count = 0)
    {
        Id = record.Id;
        Name = record.Name;
        Count = count;
        ToolTip = count > 0 ? $"{record.Name} · {count} 项" : record.Name;
    }

    public override string ToString() => Name;
}

public sealed class ItemViewModel
{
    private static readonly (Color A, Color B)[] Palettes =
    {
        (Color.FromRgb(0x3D, 0xDC, 0x97), Color.FromRgb(0x0F, 0x9D, 0x63)),
        (Color.FromRgb(0x5A, 0xA9, 0xFF), Color.FromRgb(0x1F, 0x6F, 0xEB)),
        (Color.FromRgb(0x8B, 0x9D, 0xFF), Color.FromRgb(0x4F, 0x5B, 0xD5)),
        (Color.FromRgb(0xFF, 0xCA, 0x5F), Color.FromRgb(0xEF, 0x90, 0x12)),
        (Color.FromRgb(0x69, 0x75, 0x86), Color.FromRgb(0x2D, 0x37, 0x48)),
        (Color.FromRgb(0xFF, 0x7D, 0x9C), Color.FromRgb(0xD6, 0x2B, 0x5B)),
        (Color.FromRgb(0x4F, 0xDC, 0xF0), Color.FromRgb(0x08, 0x91, 0xB2)),
        (Color.FromRgb(0xFF, 0x84, 0x76), Color.FromRgb(0xD9, 0x3A, 0x2B)),
        (Color.FromRgb(0xB1, 0x8C, 0xFF), Color.FromRgb(0x7C, 0x3A, 0xED)),
        (Color.FromRgb(0x4F, 0xD1, 0xC5), Color.FromRgb(0x0D, 0x94, 0x88)),
        (Color.FromRgb(0xD2, 0xA6, 0x79), Color.FromRgb(0x9A, 0x6B, 0x2F)),
        (Color.FromRgb(0x94, 0xA3, 0xB8), Color.FromRgb(0x47, 0x55, 0x69)),
        (Color.FromRgb(0xFF, 0x9E, 0xCB), Color.FromRgb(0xDB, 0x27, 0x77)),
        (Color.FromRgb(0xB7, 0xE2, 0x6B), Color.FromRgb(0x65, 0xA3, 0x0D)),
        (Color.FromRgb(0x5B, 0x7C, 0xFA), Color.FromRgb(0x23, 0x38, 0x76)),
    };

    public ItemRecord Record { get; }
    public string Name => Record.DisplayName;
    public string Letter { get; }
    public BitmapImage? Icon { get; }
    public bool HasIcon => Icon is not null;
    public bool IsPixelIcon { get; }
    public Brush FallbackBrush { get; }
    public bool IsMissing => Record.IsMissing;
    public double Opacity => IsMissing ? 0.45 : 1.0;
    public string ToolTip { get; }

    public ItemViewModel(ItemRecord record, BitmapImage? icon)
    {
        Record = record;
        Icon = icon;
        // 直接按图标实例判断，避免与 LibraryService 的 .url 协议判断不一致。
        IsPixelIcon = AppIconMapService.IsPixelIconImage(icon);

        var trimmed = record.DisplayName.Trim();
        Letter = trimmed.Length == 0
            ? "?"
            : char.ToUpperInvariant(trimmed[0]).ToString();

        var hash = 0;
        foreach (var ch in record.DisplayName)
        {
            hash = (hash * 31 + ch) & 0x7FFFFFFF;
        }

        var palette = Palettes[hash % Palettes.Length];
        var brush = new LinearGradientBrush(
            palette.A,
            palette.B,
            new System.Windows.Point(0, 0),
            new System.Windows.Point(1, 1));
        brush.Freeze();
        FallbackBrush = brush;

        var extension = FileKindCatalog.SafeExtension(
            string.IsNullOrWhiteSpace(record.TargetPath)
                ? record.OriginalFileName
                : record.TargetPath);
        var kindLabel = FileKindCatalog.DisplayLabel(record.Kind, extension);
        var path = string.IsNullOrWhiteSpace(record.TargetPath)
            ? record.OriginalDesktopPath
            : record.TargetPath;
        ToolTip = IsMissing
            ? $"{record.DisplayName}\n{kindLabel} · 文件已丢失"
            : $"{record.DisplayName}\n{kindLabel}\n{path}";
    }

}

public sealed class ImportCandidateViewModel : INotifyPropertyChanged
{
    private bool _isSelected = true;

    public DesktopCandidate Candidate { get; }
    public string Name => Candidate.Name;
    public string TypeLabel => Candidate.TypeLabel;
    public string Detail =>
        $"{Candidate.SourceLabel} · {Candidate.TypeLabel} · {System.IO.Path.GetFileName(Candidate.Path)}";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ImportCandidateViewModel(DesktopCandidate candidate)
    {
        Candidate = candidate;
    }
}
