using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DeskBox.Models;
using DeskBox.Services;

namespace DeskBox.Views;

public partial class ImportWindow : Window
{
    private readonly LibraryService _library;
    private readonly ConfigService _config;
    private readonly ThemeService _theme;
    private readonly List<ImportCandidateViewModel> _candidates;

    private bool _importing;
    private bool _finished;

    public bool ImportedAny { get; private set; }

    public ImportWindow(LibraryService library, ConfigService config, ThemeService theme)
    {
        _library = library;
        _config = config;
        _theme = theme;

        InitializeComponent();

        var existing = new HashSet<string>(
            _library.AllItems
                .Select(i => i.OriginalDesktopPath)
                .Where(p => !string.IsNullOrWhiteSpace(p)),
            StringComparer.OrdinalIgnoreCase);

        _candidates = DesktopScanner.Scan()
            .Where(c => !existing.Contains(c.Path))
            .Select(c => new ImportCandidateViewModel(c))
            .ToList();

        foreach (var candidate in _candidates)
        {
            candidate.PropertyChanged += Candidate_PropertyChanged;
        }

        CandidateList.ItemsSource = _candidates;
        ScanSummary.Text = _candidates.Count > 0
            ? $"找到 {_candidates.Count} 个项目"
            : "桌面上没有找到可收纳的项目";
        NoItemsText.Visibility = _candidates.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SelectAllButton.Visibility = _candidates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        UpdateSelectionUi();

        SourceInitialized += (_, _) => ApplyTheme();
        _theme.Changed += Theme_Changed;
        Closed += (_, _) => _theme.Changed -= Theme_Changed;
    }

    private void ApplyTheme()
    {
        var result = WindowBackdrop.Apply(this, _theme.IsDark);
        Root.SetResourceReference(
            Border.BackgroundProperty,
            result.Kind == BackdropKind.Solid ? "SolidPanelBrush" : "PanelTintBrush");
    }

    private void Theme_Changed(object? sender, EventArgs e) => ApplyTheme();

    private void Candidate_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImportCandidateViewModel.IsSelected))
        {
            UpdateSelectionUi();
        }
    }

    private void UpdateSelectionUi()
    {
        var selected = _candidates.Count(c => c.IsSelected);

        if (!_finished)
        {
            StartButton.Content = selected > 0 ? $"开始收纳 {selected} 个" : "开始收纳";
        }

        StartButton.IsEnabled = selected > 0 && !_importing;
        SelectAllButton.Content = _candidates.Count > 0 && selected == _candidates.Count
            ? "取消全选"
            : "全选";
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_importing) return;

        var selectAll = !_candidates.All(c => c.IsSelected);
        foreach (var candidate in _candidates)
        {
            candidate.IsSelected = selectAll;
        }

        UpdateSelectionUi();
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_importing) return;
        if (_finished)
        {
            Close();
            return;
        }

        var selected = _candidates.Where(c => c.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusText.Text = "请至少选择一个项目";
            return;
        }

        var category = _library.GetDefaultCategory();
        if (category is null)
        {
            StatusText.Text = "没有可用分类";
            return;
        }

        var referenceOnly = ReferenceOnlyCheck.IsChecked == true;

        _importing = true;
        StartButton.IsEnabled = false;
        SkipButton.IsEnabled = false;
        SelectAllButton.IsEnabled = false;
        CandidateList.IsEnabled = false;
        ReferenceOnlyCheck.IsEnabled = false;
        HideIconsCheck.IsEnabled = false;
        AutoStartCheck.IsEnabled = false;

        ProgressPanel.Visibility = Visibility.Visible;
        Progress.Minimum = 0;
        Progress.Maximum = selected.Count;
        Progress.Value = 0;

        var imported = 0;
        var failures = new List<string>();

        try
        {
            for (var i = 0; i < selected.Count; i++)
            {
                var candidate = selected[i];
                StatusText.Text = $"正在收纳 {i + 1}/{selected.Count}：{candidate.Name}";
                ProgressText.Text = candidate.Detail;
                await Dispatcher.Yield(DispatcherPriority.Background);

                var outcome = _library.Import(
                    candidate.Candidate,
                    category.Id,
                    referenceOnly && candidate.Candidate.Kind is "shortcut" or "url");
                if (outcome.Success)
                {
                    imported++;
                }
                else
                {
                    failures.Add($"{candidate.Name}：{outcome.Message}");
                }

                Progress.Value = i + 1;
            }
        }
        catch (Exception ex)
        {
            failures.Add(ex.Message);
        }
        finally
        {
            _importing = false;
            SkipButton.IsEnabled = true;
            _finished = true;
            StartButton.Content = "完成";
            StartButton.IsEnabled = true;
            CandidateList.IsEnabled = true;
        }

        ImportedAny = imported > 0;

        var extras = new List<string>();
        if (HideIconsCheck.IsChecked == true)
        {
            if (DesktopIconService.SetVisible(false, out _))
            {
                _config.Settings.DesktopIconsHidden = true;
            }
            else
            {
                extras.Add("隐藏桌面图标失败");
            }
        }

        if (AutoStartCheck.IsChecked == true)
        {
            StartupService.SetEnabled(true);
            _config.Settings.AutoStart = true;
        }

        _config.Settings.FirstRunCompleted = true;
        _config.SaveNow();

        StatusText.Text = failures.Count == 0
            ? $"已收纳 {imported} 个项目"
            : $"已收纳 {imported} 个，失败 {failures.Count} 个";
        ProgressText.Text = failures.Count == 0
            ? "完成"
            : string.Join("；", failures.Take(3)) + (failures.Count > 3 ? "…" : "");
        if (extras.Count > 0)
        {
            ProgressText.Text += " · " + string.Join("；", extras);
        }

        UpdateSelectionUi();
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_importing) return;

        _config.Settings.FirstRunCompleted = true;
        _config.SaveNow();
        Close();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_importing)
        {
            e.Cancel = true;
            return;
        }

        if (!_finished)
        {
            _config.Settings.FirstRunCompleted = true;
            _config.SaveNow();
        }
    }
}
