using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskBox.Models;
using DeskBox.Services;
using DeskBox.Services.Battery;
using Microsoft.Win32;

namespace DeskBox.Views;

public partial class PanelWindow : Window
{
    private const string ItemDragFormat = "DeskBox.Item";
    private const string CategoryDragFormat = "DeskBox.Category";

    private readonly ThemeService _theme;
    private readonly ConfigService _config;
    private readonly LibraryService _library;
    private readonly HotkeyService _hotkey;
    private readonly Action _importRequested;
    private readonly BatteryWidgetService _battery;

    private ObservableCollection<CategoryViewModel> _categories = new();
    private CategoryViewModel? _selectedCategory;
    private DispatcherTimer? _launchTimer;
    private bool _ready;
    private bool _hiding;
    private bool _closed;
    private bool _refreshing;

    private Func<string?, string?>? _promptHandler;
    private bool _promptHasInput;

    private Point _dragStart;
    private ItemViewModel? _dragCandidate;
    private bool _suppressLaunch;

    private Point _tabDragStart;
    private CategoryViewModel? _tabDragCandidate;

    private bool _settingsRefreshing;
    private bool _capturingHotkey;

    private PickerTarget? _pickerTarget;
    private Color _pickerColor;
    private double _pickerHue;
    private double _pickerSaturation;
    private double _pickerValue;
    private bool _svDragging;
    private bool _hueDragging;

    private enum PickerTarget
    {
        Background,
        Foreground,
    }

    public PanelWindow(
        ThemeService theme,
        ConfigService config,
        LibraryService library,
        HotkeyService hotkey,
        Action importRequested,
        BatteryWidgetService battery)
    {
        _theme = theme;
        _config = config;
        _library = library;
        _hotkey = hotkey;
        _importRequested = importRequested;
        _battery = battery;

        InitializeComponent();

        var version = typeof(PanelWindow).Assembly.GetName().Version;
        SettingsVersion.Text = version is null
            ? string.Empty
            : $"v{version.Major}.{version.Minor}.{version.Build}";
        SettingsFooter.Text = "DeskBox · 本地运行 · 无网络请求";

        SourceInitialized += (_, _) => ApplyTheme();
        _theme.Changed += Theme_Changed;
        _library.Changed += Library_Changed;
        _battery.OptionsChanged += Battery_OptionsChanged;
        Closed += (_, _) =>
        {
            _closed = true;
            _theme.Changed -= Theme_Changed;
            _library.Changed -= Library_Changed;
            _battery.OptionsChanged -= Battery_OptionsChanged;
        };

        ReloadCategories();
        _ready = true;
        UpdatePlaceholder();
        RefreshItems();
    }

    public void ShowPanel(Window ball, string edge)
    {
        WindowPlacement.PlacePanel(this, ball, edge);

        if (IsVisible)
        {
            Activate();
            SearchBox.Focus();
            SearchBox.SelectAll();
            ReloadCategories();
            RefreshItems();
            return;
        }

        ClosePrompt();
        CloseColorPicker();
        CloseSettings(restoreFocus: false);
        ReloadCategories();
        RefreshItems();

        _hiding = false;
        Root.BeginAnimation(UIElement.OpacityProperty, null);
        RootTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        Root.Opacity = 0;
        RootTranslate.X = 10;

        Show();
        Activate();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        Root.BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)) { EasingFunction = ease });
        RootTranslate.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });

        Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible) return;
            Activate();
            SearchBox.Focus();
            SearchBox.SelectAll();
        }, DispatcherPriority.Input);
    }

    public void HidePanel()
    {
        if (!IsVisible || _hiding) return;
        _hiding = true;

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            _hiding = false;
            if (_closed) return;

            Hide();
            Root.BeginAnimation(UIElement.OpacityProperty, null);
            RootTranslate.BeginAnimation(TranslateTransform.XProperty, null);
            Root.Opacity = 1;
            RootTranslate.X = 0;
            ClosePrompt();
            CloseColorPicker();
            CloseSettings(restoreFocus: false);
            ResetSearch();
        };

        Root.BeginAnimation(UIElement.OpacityProperty, fade);
        RootTranslate.BeginAnimation(
            TranslateTransform.XProperty,
            new DoubleAnimation(0, 10, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });
    }

    public void HideImmediately()
    {
        if (!IsVisible) return;

        _hiding = false;
        Root.BeginAnimation(UIElement.OpacityProperty, null);
        RootTranslate.BeginAnimation(TranslateTransform.XProperty, null);
        Hide();
        Root.Opacity = 1;
        RootTranslate.X = 0;
        ClosePrompt();
        CloseColorPicker();
        CloseSettings(restoreFocus: false);
        ResetSearch();
    }

    public void Reposition(Window ball, string edge)
    {
        if (IsVisible)
        {
            WindowPlacement.PlacePanel(this, ball, edge);
        }
    }

    private void ReloadCategories()
    {
        var selectedId = _selectedCategory?.Id;

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _library.AllItems)
        {
            counts[item.CategoryId] = counts.TryGetValue(item.CategoryId, out var count)
                ? count + 1
                : 1;
        }

        _refreshing = true;
        _categories = new ObservableCollection<CategoryViewModel>(
            _library.Categories.Select(c => new CategoryViewModel(
                c, counts.TryGetValue(c.Id, out var n) ? n : 0)));
        CategoryTabs.ItemsSource = _categories;

        var selected = _categories.FirstOrDefault(c => c.Id == selectedId)
                       ?? _categories.FirstOrDefault();
        CategoryTabs.SelectedItem = selected;
        _selectedCategory = selected;
        _refreshing = false;
    }

    private void SelectCategory(string categoryId)
    {
        ReloadCategories();
        var match = _categories.FirstOrDefault(c => c.Id == categoryId);
        if (match is not null)
        {
            CategoryTabs.SelectedItem = match;
        }

        RefreshItems();
    }

    private void Library_Changed(object? sender, EventArgs e)
    {
        if (!IsVisible || _refreshing)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible) return;
            ReloadCategories();
            RefreshItems();
        }, DispatcherPriority.Background);
    }

    private void ResetSearch()
    {
        if (SearchBox.Text.Length > 0)
        {
            SearchBox.Text = string.Empty;
        }

        UpdatePlaceholder();
        RefreshItems();
    }

    private void ApplyTheme()
    {
        var result = WindowBackdrop.Apply(this, _theme.IsDark);
        Root.SetResourceReference(
            Border.BackgroundProperty,
            result.Kind == BackdropKind.Solid ? "SolidPanelBrush" : "PanelTintBrush");
    }

    private void Theme_Changed(object? sender, EventArgs e) => ApplyTheme();

    private void Panel_Deactivated(object? sender, EventArgs e)
    {
        // 球获得焦点、右键菜单 / 文件对话框弹出时也会触发 Deactivated。
        // 只有前台切到其它进程时才真正收起面板。
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible) return;

            var foreground = GetForegroundWindow();
            GetWindowThreadProcessId(foreground, out var processId);
            if (processId == (uint)Environment.ProcessId)
            {
                return;
            }

            HidePanel();
        }, DispatcherPriority.Input);
    }

    private void CategoryTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _refreshing || CategoryTabs.SelectedItem is not CategoryViewModel category)
        {
            return;
        }

        _selectedCategory = category;

        if (SearchBox.Text.Length > 0)
        {
            SearchBox.Text = string.Empty; // 触发 TextChanged 刷新
        }
        else
        {
            RefreshItems();
        }
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        UpdatePlaceholder();
        RefreshItems();
    }

    private void UpdatePlaceholder()
    {
        if (SearchPlaceholder is null || SearchBox is null) return;
        SearchPlaceholder.Visibility = string.IsNullOrEmpty(SearchBox.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void RefreshItems()
    {
        if (!_ready || SearchBox is null) return;

        var selectedId = (ItemsList.SelectedItem as ItemViewModel)?.Record.Id;
        var query = SearchBox.Text.Trim();
        List<ItemRecord> records;

        if (query.Length > 0)
        {
            records = _library.AllItems
                .Where(i => Matches(i, query))
                .ToList();
        }
        else if (_selectedCategory is not null)
        {
            records = _library.GetItems(_selectedCategory.Id).ToList();
        }
        else
        {
            records = new List<ItemRecord>();
        }

        var items = new List<ItemViewModel>(records.Count);
        _refreshing = true;
        try
        {
            foreach (var record in records)
            {
                BitmapImage? icon = null;
                try
                {
                    icon = _library.GetIcon(record);
                }
                catch (Exception)
                {
                    // 图标失败时回退到字母块。
                }

                items.Add(new ItemViewModel(record, icon));
            }
        }
        finally
        {
            _refreshing = false;
        }

        ItemsList.ItemsSource = items;
        ItemsList.SelectedItem = items.FirstOrDefault(i => i.Record.Id == selectedId);
        EmptyState.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        FooterLeft.Text = query.Length > 0
            ? $"全部分类 · {items.Count} 个结果"
            : $"{items.Count} 个项目";

        if (items.Count == 0)
        {
            if (query.Length > 0)
            {
                EmptyTitle.Text = "没有找到结果";
                EmptyDesc.Text = "换个关键词试试";
            }
            else if (_library.AllItems.Count == 0)
            {
                EmptyTitle.Text = "还没有收纳任何项目";
                EmptyDesc.Text = "拖入文件或文件夹，Ctrl+V 粘贴，或从桌面导入";
            }
            else
            {
                EmptyTitle.Text = "这个分类还是空的";
                EmptyDesc.Text = "拖入文件或文件夹，Ctrl+V 粘贴，或点右上角添加文件";
            }
        }
    }

    private static bool Matches(ItemRecord item, string query)
    {
        return item.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               item.OriginalFileName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
               (item.TargetPath?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    // ==================== 条目交互 ====================

    private void ItemsList_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _suppressLaunch = false;
        _dragStart = e.GetPosition(ItemsList);
        _dragCandidate = null;

        if (SearchBox.Text.Length > 0)
        {
            return;
        }

        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is ItemViewModel item)
        {
            _dragCandidate = item;
        }
    }

    private void ItemsList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCandidate is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var position = e.GetPosition(ItemsList);
        if (Math.Abs(position.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var item = _dragCandidate;
        _dragCandidate = null;

        try
        {
            var data = new DataObject(ItemDragFormat, item.Record.Id);
            DragDrop.DoDragDrop(ItemsList, data, DragDropEffects.Move);
        }
        finally
        {
            _suppressLaunch = true;
            DropMarker.Visibility = Visibility.Collapsed;
        }
    }

    private void ItemsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_suppressLaunch)
        {
            _suppressLaunch = false;
            return;
        }

        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is ItemViewModel item)
        {
            LaunchItem(item);
        }
    }

    private void LaunchItem(ItemViewModel item)
    {
        if (item.IsMissing)
        {
            FooterLeft.Text = "文件已丢失";
            return;
        }

        if (!_library.Launch(item.Record, out var error))
        {
            FooterLeft.Text = string.IsNullOrEmpty(error) ? "启动失败" : $"启动失败：{error}";
            return;
        }

        FooterLeft.Text = $"已启动「{item.Name}」";

        _launchTimer?.Stop();
        _launchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        _launchTimer.Tick += (_, _) =>
        {
            _launchTimer?.Stop();
            _launchTimer = null;
            HidePanel();
        };
        _launchTimer.Start();
    }

    private void LaunchSelected()
    {
        var item = ItemsList.SelectedItem as ItemViewModel
                   ?? ItemsList.Items.Cast<object>().FirstOrDefault() as ItemViewModel;
        if (item is not null)
        {
            LaunchItem(item);
        }
    }

    private void ItemsList_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is not ItemViewModel item)
        {
            return;
        }

        e.Handled = true;
        ItemsList.SelectedItem = item;
        ItemsList.Focus();
        ShowItemMenu(item);
    }

    private void ShowItemMenu(ItemViewModel item)
    {
        var menu = CreateMenu(ItemsList);

        menu.Items.Add(CreateMenuItem("打开", () => LaunchItem(item), !item.IsMissing));
        menu.Items.Add(CreateMenuItem("打开所在位置", () =>
        {
            if (!_library.OpenLocation(item.Record, out var error))
            {
                FooterLeft.Text = $"定位失败：{error}";
            }
        }, !item.IsMissing));

        menu.Items.Add(CreateSeparator());

        menu.Items.Add(CreateMenuItem("重命名…", () => RenameItemPrompt(item)));
        menu.Items.Add(CreateMenuItem("更换图标…", () => ChangeIcon(item)));
        menu.Items.Add(CreateMenuItem("恢复默认图标", () =>
        {
            var ok = _library.SetCustomIcon(item.Record, null, out var detail);
            FooterLeft.Text = ok ? "已恢复默认图标" : $"恢复失败：{detail}";
        }));

        var others = _categories
            .Where(c => !string.Equals(c.Id, item.Record.CategoryId, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (others.Count > 0)
        {
            menu.Items.Add(CreateSeparator());
            foreach (var category in others)
            {
                menu.Items.Add(CreateMenuItem($"移动到「{category.Name}」", () =>
                {
                    if (_library.MoveItem(item.Record, category.Id, int.MaxValue, out var detail))
                    {
                        FooterLeft.Text = detail;
                    }
                    else
                    {
                        FooterLeft.Text = $"移动失败：{detail}";
                    }
                }));
            }
        }

        menu.Items.Add(CreateSeparator());

        if (!string.IsNullOrWhiteSpace(item.Record.StoredFile))
        {
            menu.Items.Add(CreateMenuItem("还原到桌面", () =>
            {
                var ok = _library.Restore(item.Record, out var detail);
                FooterLeft.Text = ok ? $"已还原：{detail}" : $"还原失败：{detail}";
            }));
            menu.Items.Add(CreateMenuItem(
                "删除（回收站）…",
                () => DeleteItemPrompt(item),
                icon: AppIconMapService.GetIcon(PixelIconKind.RecycleBin)));
        }
        else
        {
            menu.Items.Add(CreateMenuItem("从列表移除", () =>
            {
                _library.Restore(item.Record, out var detail);
                FooterLeft.Text = detail;
            }, icon: AppIconMapService.GetIcon(PixelIconKind.RecycleBin)));
        }

        menu.IsOpen = true;
    }

    private void RenameItemPrompt(ItemViewModel item)
    {
        ShowPrompt(
            "重命名",
            "只修改显示名称，不会改动实际文件名。",
            item.Name,
            "保存",
            false,
            value =>
            {
                if (!_library.RenameItem(item.Record, value, out var detail))
                {
                    return detail;
                }

                return null;
            });
    }

    private void DeleteItemPrompt(ItemViewModel item)
    {
        ShowPrompt(
            $"删除「{item.Name}」？",
            "文件会移到系统回收站，可以随时还原。",
            null,
            "删除",
            true,
            _ =>
            {
                var ok = _library.Delete(item.Record, out var detail);
                if (ok)
                {
                    FooterLeft.Text = detail;
                    return null;
                }

                return detail;
            });
    }

    private void ChangeIcon(ItemViewModel item)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择图标或程序",
            Filter = "图标与程序 (*.ico;*.png;*.exe;*.lnk)|*.ico;*.png;*.exe;*.lnk|" +
                     "图片 (*.png;*.jpg;*.bmp;*.gif)|*.png;*.jpg;*.bmp;*.gif|所有文件 (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var ok = _library.SetCustomIcon(item.Record, dialog.FileName, out var detail);
        FooterLeft.Text = ok ? "图标已更换" : $"更换失败：{detail}";
    }

    // ==================== 拖放 ====================

    private void ItemsHost_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            DropMarker.Visibility = Visibility.Collapsed;
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(ItemDragFormat) is not string id)
        {
            return;
        }

        if (_selectedCategory is null || SearchBox.Text.Length > 0)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = DragDropEffects.Move;
        var (_, marker) = ComputeDropTarget(e.GetPosition(ItemsHost), id);
        ShowDropMarker(marker);
        e.Handled = true;
    }

    private void ItemsHost_DragLeave(object sender, DragEventArgs e)
    {
        DropMarker.Visibility = Visibility.Collapsed;
    }

    private void ItemsHost_Drop(object sender, DragEventArgs e)
    {
        DropMarker.Visibility = Visibility.Collapsed;

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _ = ImportReferencePaths(files, _selectedCategory?.Id);
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(ItemDragFormat) is not string id ||
            _selectedCategory is null ||
            SearchBox.Text.Length > 0)
        {
            return;
        }

        var record = _library.AllItems.FirstOrDefault(i => i.Id == id);
        if (record is null)
        {
            return;
        }

        var (index, _) = ComputeDropTarget(e.GetPosition(ItemsHost), id);
        if (_library.MoveItem(record, _selectedCategory.Id, index, out var detail))
        {
            FooterLeft.Text = detail;
        }
        else
        {
            FooterLeft.Text = $"移动失败：{detail}";
        }

        e.Handled = true;
    }

    private void CategoryTabs_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _tabDragStart = e.GetPosition(CategoryTabs);
        _tabDragCandidate = null;

        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is CategoryViewModel category)
        {
            _tabDragCandidate = category;
        }
    }

    private void CategoryTabs_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_tabDragCandidate is null || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var position = e.GetPosition(CategoryTabs);
        if (Math.Abs(position.X - _tabDragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(position.Y - _tabDragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var category = _tabDragCandidate;
        _tabDragCandidate = null;

        try
        {
            var data = new DataObject(CategoryDragFormat, category.Id);
            DragDrop.DoDragDrop(CategoryTabs, data, DragDropEffects.Move);
        }
        finally
        {
            TabDropMarker.Visibility = Visibility.Collapsed;
        }
    }

    private void CategoryTabs_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            TabDropMarker.Visibility = Visibility.Collapsed;
            e.Handled = true;
        }
        else if (e.Data.GetData(CategoryDragFormat) is string categoryId)
        {
            e.Effects = DragDropEffects.Move;
            var (_, marker) = ComputeTabDropTarget(e.GetPosition(TabDropLayer), categoryId);
            ShowTabDropMarker(marker);
            e.Handled = true;
        }
        else if (e.Data.GetData(ItemDragFormat) is string)
        {
            e.Effects = DragDropEffects.Move;
            TabDropMarker.Visibility = Visibility.Collapsed;
            e.Handled = true;
        }
    }

    private void CategoryTabs_DragLeave(object sender, DragEventArgs e)
    {
        TabDropMarker.Visibility = Visibility.Collapsed;
    }

    private void CategoryTabs_Drop(object sender, DragEventArgs e)
    {
        TabDropMarker.Visibility = Visibility.Collapsed;

        if (e.Data.GetData(CategoryDragFormat) is string categoryId)
        {
            var (index, _) = ComputeTabDropTarget(e.GetPosition(TabDropLayer), categoryId);
            if (_library.MoveCategory(categoryId, index, out var movedName))
            {
                ReloadCategories();
                RefreshItems();
                FooterLeft.Text = $"已调整分类顺序：{movedName}";
            }
            else
            {
                FooterLeft.Text = $"排序失败：{movedName}";
            }

            e.Handled = true;
            return;
        }

        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is not CategoryViewModel category)
        {
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _ = ImportReferencePaths(files, category.Id);
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(ItemDragFormat) is not string id)
        {
            return;
        }

        var record = _library.AllItems.FirstOrDefault(i => i.Id == id);
        if (record is null)
        {
            return;
        }

        if (_library.MoveItem(record, category.Id, int.MaxValue, out var detail))
        {
            FooterLeft.Text = detail;
        }
        else
        {
            FooterLeft.Text = $"移动失败：{detail}";
        }

        e.Handled = true;
    }

    private (int Index, Rect? Marker) ComputeTabDropTarget(Point position, string draggedId)
    {
        var others = _categories
            .Where(c => !string.Equals(c.Id, draggedId, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (others.Count == 0)
        {
            return (0, null);
        }

        var rects = new List<(int Order, Rect Rect)>(others.Count);
        for (var i = 0; i < CategoryTabs.Items.Count; i++)
        {
            if (CategoryTabs.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container ||
                container.DataContext is not CategoryViewModel category)
            {
                continue;
            }

            var order = others.FindIndex(c =>
                string.Equals(c.Id, category.Id, StringComparison.OrdinalIgnoreCase));
            if (order < 0)
            {
                continue;
            }

            var topLeft = container.TranslatePoint(new Point(0, 0), TabDropLayer);
            rects.Add((order, new Rect(topLeft, container.RenderSize)));
        }

        if (rects.Count == 0)
        {
            return (others.Count, null);
        }

        var first = rects[0].Rect;
        if (position.Y < first.Top)
        {
            return (0, TabMarkerBefore(first));
        }

        var last = rects[^1].Rect;
        if (position.Y > last.Bottom)
        {
            return (others.Count, TabMarkerAfter(last));
        }

        var bestOrder = 0;
        var bestRect = first;
        var bestDistance = double.MaxValue;
        var afterCenter = false;

        foreach (var (order, rect) in rects)
        {
            var centerX = rect.Left + rect.Width / 2;
            var centerY = rect.Top + rect.Height / 2;
            var dx = position.X - centerX;
            var dy = position.Y - centerY;
            var distance = dx * dx + dy * dy;

            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestOrder = order;
                bestRect = rect;
                afterCenter = position.X > centerX;
            }
        }

        var index = Math.Clamp(bestOrder + (afterCenter ? 1 : 0), 0, others.Count);
        return (index, afterCenter ? TabMarkerAfter(bestRect) : TabMarkerBefore(bestRect));
    }

    private static Rect TabMarkerBefore(Rect rect) =>
        new(rect.Left + 1, rect.Top + (rect.Height - 22) / 2, 2, 22);

    private static Rect TabMarkerAfter(Rect rect) =>
        new(rect.Right - 3, rect.Top + (rect.Height - 22) / 2, 2, 22);

    private void ShowTabDropMarker(Rect? marker)
    {
        if (marker is not { } rect)
        {
            TabDropMarker.Visibility = Visibility.Collapsed;
            return;
        }

        Canvas.SetLeft(TabDropMarker, rect.X);
        Canvas.SetTop(TabDropMarker, rect.Y);
        TabDropMarker.Visibility = Visibility.Visible;
    }

    private async Task ImportReferencePaths(IEnumerable<string> paths, string? categoryId)
    {
        var files = paths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (files.Count == 0)
        {
            return;
        }

        var imported = 0;
        var skipped = 0;
        var firstError = string.Empty;

        foreach (var file in files)
        {
            var outcome = _library.ImportReference(file, categoryId);
            if (outcome.Success)
            {
                imported++;
            }
            else
            {
                skipped++;
                if (firstError.Length == 0 && outcome.Message != "已经在收纳库中")
                {
                    firstError = $"{Path.GetFileName(file)}：{outcome.Message}";
                }
            }

            // 多选/大文件夹时让 UI 有机会刷新，避免一次性卡住。
            await Dispatcher.Yield(DispatcherPriority.Background);
        }

        if (imported > 0)
        {
            FooterLeft.Text = skipped > 0
                ? $"已引用 {imported} 项，跳过 {skipped} 项"
                : $"已引用 {imported} 项";
        }
        else
        {
            FooterLeft.Text = firstError.Length > 0 ? $"未能添加：{firstError}" : "已经在收纳库中";
        }
    }

    private (int Index, Rect? Marker) ComputeDropTarget(System.Windows.Point position, string draggedId)
    {
        var others = ItemsList.Items
            .Cast<ItemViewModel>()
            .Where(i => !string.Equals(i.Record.Id, draggedId, StringComparison.Ordinal))
            .ToList();

        if (others.Count == 0)
        {
            return (0, null);
        }

        var rects = new List<(int Order, Rect Rect)>(others.Count);
        for (var i = 0; i < ItemsList.Items.Count; i++)
        {
            if (ItemsList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container ||
                container.DataContext is not ItemViewModel item)
            {
                continue;
            }

            var order = others.FindIndex(x => x.Record.Id == item.Record.Id);
            if (order < 0)
            {
                continue;
            }

            var topLeft = container.TranslatePoint(new System.Windows.Point(0, 0), ItemsHost);
            rects.Add((order, new Rect(topLeft, container.RenderSize)));
        }

        if (rects.Count == 0)
        {
            return (Math.Clamp(others.Count, 0, others.Count), null);
        }

        var lastRect = rects[^1].Rect;
        if (position.Y > lastRect.Bottom)
        {
            return (others.Count, MarkerAfter(lastRect));
        }

        var firstRect = rects[0].Rect;
        if (position.Y < firstRect.Top)
        {
            return (0, MarkerBefore(firstRect));
        }

        var best = 0;
        var bestDistance = double.MaxValue;
        var bestRect = rects[0].Rect;
        var afterCenter = false;

        foreach (var (order, rect) in rects)
        {
            var centerX = rect.Left + rect.Width / 2;
            var centerY = rect.Top + rect.Height / 2;
            var dx = position.X - centerX;
            var dy = position.Y - centerY;
            var distance = dx * dx + dy * dy;

            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = order;
                bestRect = rect;
                afterCenter = position.X > centerX;
            }
        }

        var index = Math.Clamp(best + (afterCenter ? 1 : 0), 0, others.Count);
        return (index, afterCenter ? MarkerAfter(bestRect) : MarkerBefore(bestRect));
    }

    private static Rect MarkerBefore(Rect rect) =>
        new(rect.Left + 1, rect.Top + 12, 2, Math.Max(24, rect.Height - 24));

    private static Rect MarkerAfter(Rect rect) =>
        new(rect.Right - 3, rect.Top + 12, 2, Math.Max(24, rect.Height - 24));

    private void ShowDropMarker(Rect? marker)
    {
        if (marker is not { } rect)
        {
            DropMarker.Visibility = Visibility.Collapsed;
            return;
        }

        DropMarker.Height = rect.Height;
        Canvas.SetLeft(DropMarker, rect.X);
        Canvas.SetTop(DropMarker, rect.Y);
        DropMarker.Visibility = Visibility.Visible;
    }

    // ==================== 分类交互 ====================

    private void NewCategoryButton_Click(object sender, RoutedEventArgs e) => NewCategoryPrompt();

    private void NewCategoryPrompt()
    {
        ShowPrompt(
            "新建分类",
            "分类显示在顶部标签栏，可用 Ctrl+1…9 快速切换。",
            string.Empty,
            "创建",
            false,
            value =>
            {
                var category = _library.CreateCategory(value, out var detail);
                if (category is null)
                {
                    return detail;
                }

                SelectCategory(category.Id);
                FooterLeft.Text = $"已创建分类「{category.Name}」";
                return null;
            });
    }

    private void CategoryTabs_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        e.Handled = true;

        if (container?.DataContext is not CategoryViewModel category)
        {
            var emptyMenu = CreateMenu(CategoryTabs);
            emptyMenu.Items.Add(CreateMenuItem("新建分类…", NewCategoryPrompt));
            emptyMenu.IsOpen = true;
            return;
        }

        CategoryTabs.SelectedItem = category;
        var menu = CreateMenu(CategoryTabs);

        var ordered = _library.Categories.ToList();
        var index = ordered.FindIndex(c =>
            string.Equals(c.Id, category.Id, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
        {
            menu.Items.Add(CreateMenuItem(
                "前移一位", () => MoveCategoryBy(category, -1), index > 0));
            menu.Items.Add(CreateMenuItem(
                "后移一位", () => MoveCategoryBy(category, 1), index < ordered.Count - 1));
            menu.Items.Add(CreateSeparator());
        }

        menu.Items.Add(CreateMenuItem("重命名分类…", () => RenameCategoryPrompt(category)));
        menu.Items.Add(CreateMenuItem(
            "删除分类…",
            () => DeleteCategoryPrompt(category),
            _categories.Count > 1));
        menu.IsOpen = true;
    }

    private void CategoryTabs_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        if (container?.DataContext is CategoryViewModel category)
        {
            e.Handled = true;
            RenameCategoryPrompt(category);
        }
    }

    private void MoveCategoryBy(CategoryViewModel category, int delta)
    {
        var ordered = _library.Categories.ToList();
        var index = ordered.FindIndex(c =>
            string.Equals(c.Id, category.Id, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return;
        }

        var target = Math.Clamp(index + delta, 0, ordered.Count - 1);
        if (target == index)
        {
            return;
        }

        if (_library.MoveCategory(category.Id, target, out var detail))
        {
            ReloadCategories();
            RefreshItems();
            FooterLeft.Text = delta < 0 ? $"「{detail}」已前移" : $"「{detail}」已后移";
        }
    }

    private void RenameCategoryPrompt(CategoryViewModel category)
    {
        ShowPrompt(
            "重命名分类",
            "分类名最多 24 个字符。",
            category.Name,
            "保存",
            false,
            value =>
            {
                if (!_library.RenameCategory(category.Id, value, out var detail))
                {
                    return detail;
                }

                SelectCategory(category.Id);
                return null;
            });
    }

    private void DeleteCategoryPrompt(CategoryViewModel category)
    {
        var others = _library.Categories
            .Where(c => !string.Equals(c.Id, category.Id, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.Order)
            .ToList();

        if (others.Count == 0)
        {
            FooterLeft.Text = "至少保留一个分类";
            return;
        }

        var count = _library.AllItems.Count(i =>
            string.Equals(i.CategoryId, category.Id, StringComparison.OrdinalIgnoreCase));

        ShowPrompt(
            $"删除分类「{category.Name}」？",
            count > 0
                ? $"{count} 个项目会移到「{others[0].Name}」，不会删除文件。"
                : "分类下没有项目。",
            null,
            "删除",
            true,
            _ =>
            {
                if (!_library.DeleteCategory(category.Id, out var detail))
                {
                    return detail;
                }

                ReloadCategories();
                RefreshItems();
                FooterLeft.Text = detail;
                return null;
            });
    }

    // ==================== 输入 / 确认浮层 ====================

    private void ShowPrompt(
        string title,
        string hint,
        string? initial,
        string okText,
        bool danger,
        Func<string?, string?> handler)
    {
        _promptHandler = handler;
        _promptHasInput = initial is not null;

        PromptTitle.Text = title;
        PromptHint.Text = hint;
        PromptInput.Text = initial ?? string.Empty;
        PromptInputBorder.Visibility = _promptHasInput ? Visibility.Visible : Visibility.Collapsed;
        PromptStatus.Text = string.Empty;
        PromptStatus.Visibility = Visibility.Collapsed;
        PromptOk.Content = okText;
        PromptOk.Style = (Style)FindResource(
            danger ? "DangerDialogButtonStyle" : "PrimaryDialogButtonStyle");

        PromptLayer.Visibility = Visibility.Visible;

        Dispatcher.BeginInvoke(() =>
        {
            if (_promptHandler is null) return;

            if (_promptHasInput)
            {
                PromptInput.Focus();
                PromptInput.SelectAll();
            }
            else
            {
                PromptOk.Focus();
            }
        }, DispatcherPriority.Input);
    }

    private void ConfirmPrompt()
    {
        if (_promptHandler is null)
        {
            ClosePrompt();
            return;
        }

        var value = _promptHasInput ? PromptInput.Text : null;
        var error = _promptHandler(value);
        if (error is null)
        {
            ClosePrompt();
            RestoreListFocus();
            return;
        }

        PromptStatus.Text = error;
        PromptStatus.Visibility = Visibility.Visible;
        if (_promptHasInput)
        {
            PromptInput.Focus();
            PromptInput.SelectAll();
        }
    }

    private void ClosePrompt()
    {
        if (_promptHandler is null && PromptLayer.Visibility != Visibility.Visible)
        {
            return;
        }

        _promptHandler = null;
        _promptHasInput = false;
        PromptLayer.Visibility = Visibility.Collapsed;
        PromptInput.Text = string.Empty;
        PromptStatus.Text = string.Empty;
        PromptStatus.Visibility = Visibility.Collapsed;
    }

    private void CancelPromptAndRestoreFocus()
    {
        ClosePrompt();
        RestoreListFocus();
    }

    private void RestoreListFocus()
    {
        // 浮层刚隐藏时焦点还在已折叠的元素上，延后一帧再转移更可靠。
        Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible) return;

            if (ItemsList.Items.Count > 0)
            {
                if (ItemsList.SelectedIndex < 0)
                {
                    ItemsList.SelectedIndex = 0;
                }

                ItemsList.Focus();
            }
            else
            {
                SearchBox.Focus();
            }
        }, DispatcherPriority.Input);
    }

    private void PromptOk_Click(object sender, RoutedEventArgs e) => ConfirmPrompt();

    private void PromptCancel_Click(object sender, RoutedEventArgs e)
    {
        ClosePrompt();
        RestoreListFocus();
    }

    private void PromptLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, PromptLayer))
        {
            ClosePrompt();
            RestoreListFocus();
        }
    }

    private void PromptInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ConfirmPrompt();
        }
    }

    // ==================== 键盘 ====================

    private void Panel_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.ImeProcessed)
        {
            return;
        }

        if (_capturingHotkey)
        {
            e.Handled = true;
            HandleHotkeyCapture(e);
            return;
        }

        if (PromptLayer.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CancelPromptAndRestoreFocus();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                ConfirmPrompt();
            }

            return;
        }

        if (ColorPickerLayer.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseColorPicker();
            }

            return;
        }

        if (SettingsLayer.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseSettings(restoreFocus: true);
            }

            return;
        }

        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;

        if (ctrl && e.Key == Key.V)
        {
            // 文件列表优先；纯文本只在非输入框焦点时才当作路径，避免抢走搜索框粘贴。
            var textInputFocused = Keyboard.FocusedElement is TextBoxBase;
            if (TryGetClipboardPaths(allowText: !textInputFocused, out var clipboardPaths))
            {
                e.Handled = true;
                _ = ImportReferencePaths(clipboardPaths, _selectedCategory?.Id);
            }
            else if (!textInputFocused)
            {
                FooterLeft.Text = "剪贴板里没有文件或路径";
            }

            return;
        }

        if (ctrl && e.Key == Key.O)
        {
            e.Handled = true;
            PickFiles();
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (SearchBox.IsKeyboardFocusWithin && SearchBox.Text.Length > 0)
            {
                SearchBox.Clear();
            }
            else
            {
                HidePanel();
            }

            return;
        }

        if (ctrl && (e.Key == Key.K || e.Key == Key.F))
        {
            e.Handled = true;
            SearchBox.Focus();
            SearchBox.SelectAll();
            return;
        }

        if (ctrl && e.Key == Key.N)
        {
            e.Handled = true;
            NewCategoryPrompt();
            return;
        }

        if (ctrl && (int)e.Key >= (int)Key.D1 && (int)e.Key <= (int)Key.D9)
        {
            var index = (int)e.Key - (int)Key.D1;
            if (index < _categories.Count)
            {
                CategoryTabs.SelectedIndex = index;
                e.Handled = true;
            }

            return;
        }

        // 搜索框里的 ↓ 也直接进入网格。TextBox 会在类处理里吞掉方向键，
        // 所以必须在窗口的 Preview 阶段拦截。
        if (e.Key == Key.Down && ItemsList.Items.Count > 0 && !ItemsList.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            if (ItemsList.SelectedIndex < 0)
            {
                ItemsList.SelectedIndex = 0;
            }

            ItemsList.Focus();
            return;
        }

        if (e.Key == Key.F2 && ItemsList.SelectedItem is ItemViewModel f2Target)
        {
            e.Handled = true;
            RenameItemPrompt(f2Target);
            return;
        }

        if (ItemsList.IsKeyboardFocusWithin)
        {
            switch (e.Key)
            {
                case Key.Left:
                    e.Handled = true;
                    MoveSelection(-1, 0);
                    return;
                case Key.Right:
                    e.Handled = true;
                    MoveSelection(1, 0);
                    return;
                case Key.Up:
                    e.Handled = true;
                    MoveSelection(0, -1);
                    return;
                case Key.Down:
                    e.Handled = true;
                    MoveSelection(0, 1);
                    return;
                case Key.Delete:
                    if (ItemsList.SelectedItem is ItemViewModel deleteTarget)
                    {
                        e.Handled = true;
                        if (!string.IsNullOrWhiteSpace(deleteTarget.Record.StoredFile))
                        {
                            DeleteItemPrompt(deleteTarget);
                        }
                        else
                        {
                            _library.Restore(deleteTarget.Record, out var detail);
                            FooterLeft.Text = detail;
                        }
                    }

                    return;
                case Key.Home:
                    if (ItemsList.Items.Count > 0)
                    {
                        e.Handled = true;
                        ItemsList.SelectedIndex = 0;
                        ItemsList.ScrollIntoView(ItemsList.Items[0]);
                    }

                    return;
                case Key.End:
                    if (ItemsList.Items.Count > 0)
                    {
                        e.Handled = true;
                        ItemsList.SelectedIndex = ItemsList.Items.Count - 1;
                        ItemsList.ScrollIntoView(ItemsList.Items[^1]);
                    }

                    return;
            }
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            LaunchSelected();
        }
    }

    private void MoveSelection(int dx, int dy)
    {
        if (ItemsList.Items.Count == 0)
        {
            return;
        }

        var index = ItemsList.SelectedIndex;
        if (index < 0)
        {
            ItemsList.SelectedIndex = 0;
            ItemsList.ScrollIntoView(ItemsList.Items[0]);
            ItemsList.Focus();
            return;
        }

        ItemsList.UpdateLayout();
        if (ItemsList.ItemContainerGenerator.ContainerFromIndex(index) is not ListBoxItem current)
        {
            return;
        }

        var origin = current.TranslatePoint(
            new System.Windows.Point(current.ActualWidth / 2, current.ActualHeight / 2),
            ItemsList);

        var best = -1;
        var bestScore = double.MaxValue;

        for (var i = 0; i < ItemsList.Items.Count; i++)
        {
            if (i == index ||
                ItemsList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem container)
            {
                continue;
            }

            var point = container.TranslatePoint(
                new System.Windows.Point(container.ActualWidth / 2, container.ActualHeight / 2),
                ItemsList);

            var deltaX = point.X - origin.X;
            var deltaY = point.Y - origin.Y;
            double primary;
            double secondary;

            if (dx != 0)
            {
                primary = deltaX * dx;
                if (primary <= 1) continue;
                secondary = Math.Abs(deltaY);
                if (secondary > 46) continue;
            }
            else
            {
                primary = deltaY * dy;
                if (primary <= 1) continue;
                secondary = Math.Abs(deltaX);
                if (secondary > 50) continue;
            }

            var score = primary + secondary * 2.5;
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }

        if (best >= 0)
        {
            ItemsList.SelectedIndex = best;
            ItemsList.ScrollIntoView(ItemsList.Items[best]);
            ItemsList.Focus();
        }
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Down && ItemsList.Items.Count > 0)
        {
            e.Handled = true;
            ItemsList.SelectedIndex = Math.Max(0, ItemsList.SelectedIndex);
            ItemsList.Focus();
        }
    }

    // ==================== 通用 ====================

    private ContextMenu CreateMenu(FrameworkElement placementTarget)
    {
        return new ContextMenu
        {
            Style = (Style)Application.Current.FindResource("ShellContextMenuStyle"),
            PlacementTarget = placementTarget,
            Placement = PlacementMode.MousePoint,
        };
    }

    private MenuItem CreateMenuItem(
        string header,
        Action action,
        bool enabled = true,
        System.Windows.Media.ImageSource? icon = null)
    {
        var item = new MenuItem
        {
            Header = header,
            Style = (Style)Application.Current.FindResource("ShellMenuItemStyle"),
            IsEnabled = enabled,
            Icon = icon,
        };
        item.Click += (_, _) => action();
        return item;
    }

    private Separator CreateSeparator()
    {
        return new Separator
        {
            Style = (Style)Application.Current.FindResource("ShellSeparatorStyle"),
        };
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        _importRequested();
    }

    private void AddPathButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = CreateMenu(AddPathButton);
        menu.Items.Add(CreateMenuItem("添加文件…", PickFiles));
        menu.Items.Add(CreateMenuItem("添加文件夹…", PickFolder));
        menu.Items.Add(CreateSeparator());
        menu.Items.Add(CreateMenuItem("从桌面导入…", () => _importRequested()));
        menu.PlacementTarget = AddPathButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void PickFiles()
    {
        var dialog = new OpenFileDialog
        {
            Title = "添加文件",
            Filter = "所有文件 (*.*)|*.*",
            Multiselect = true,
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            _ = ImportReferencePaths(dialog.FileNames, _selectedCategory?.Id);
        }
    }

    private void PickFolder()
    {
        var dialog = new OpenFolderDialog
        {
            Title = "添加文件夹",
            Multiselect = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            _ = ImportReferencePaths(dialog.FolderNames, _selectedCategory?.Id);
        }
    }

    private void ItemsHost_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        e.Handled = true;
        var menu = CreateMenu(ItemsHost);
        menu.Items.Add(CreateMenuItem("添加文件…", PickFiles));
        menu.Items.Add(CreateMenuItem("添加文件夹…", PickFolder));
        menu.Items.Add(CreateMenuItem("粘贴", PasteFromClipboard, CanReadClipboard()));
        menu.Items.Add(CreateSeparator());
        menu.Items.Add(CreateMenuItem("从桌面导入…", () => _importRequested()));
        menu.Items.Add(CreateMenuItem("新建分类…", NewCategoryPrompt));
        menu.IsOpen = true;
    }

    private void PasteFromClipboard()
    {
        if (TryGetClipboardPaths(allowText: true, out var paths))
        {
            _ = ImportReferencePaths(paths, _selectedCategory?.Id);
        }
        else
        {
            FooterLeft.Text = "剪贴板里没有文件或路径";
        }
    }

    private bool CanReadClipboard()
    {
        try
        {
            return Clipboard.ContainsFileDropList() || Clipboard.ContainsText();
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>读取剪贴板里的文件列表；纯文本时仅在所有非空行都是存在的路径时才导入。</summary>
    private bool TryGetClipboardPaths(bool allowText, out List<string> paths)
    {
        paths = new List<string>();

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    foreach (var path in Clipboard.GetFileDropList())
                    {
                        if (!string.IsNullOrWhiteSpace(path))
                        {
                            paths.Add(path);
                        }
                    }

                    return paths.Count > 0;
                }

                if (!allowText || !Clipboard.ContainsText())
                {
                    return false;
                }

                var lines = Clipboard.GetText()
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(line => line.Trim().Trim('"').Trim())
                    .Where(line => line.Length > 0)
                    .ToList();

                if (lines.Count == 0 || lines.Count > 200)
                {
                    return false;
                }

                foreach (var line in lines)
                {
                    if (!File.Exists(line) && !Directory.Exists(line))
                    {
                        paths.Clear();
                        return false;
                    }

                    paths.Add(line);
                }

                return paths.Count > 0;
            }
            catch (Exception) when (attempt < 2)
            {
                Thread.Sleep(30);
            }
            catch (Exception)
            {
                return false;
            }
        }

        return false;
    }

    // ==================== 设置页 ====================

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (SettingsLayer.Visibility == Visibility.Visible)
        {
            CloseSettings(restoreFocus: true);
            return;
        }

        ShowSettings();
    }

    private void ShowSettings()
    {
        ClosePrompt();
        CloseColorPicker();
        CancelHotkeyCapture();

        _settingsRefreshing = true;
        try
        {
            ThemeSystemRadio.IsChecked = _theme.Mode == ThemeMode.System;
            ThemeLightRadio.IsChecked = _theme.Mode == ThemeMode.Light;
            ThemeDarkRadio.IsChecked = _theme.Mode == ThemeMode.Dark;
            ThemeCustomRadio.IsChecked = _theme.Mode == ThemeMode.Custom;

            AutoStartToggle.IsChecked = StartupService.IsEnabled();
            _config.Settings.AutoStart = AutoStartToggle.IsChecked == true;

            var visible = DesktopIconService.TryGetVisible(out _);
            IconsToggle.IsEnabled = visible.HasValue;
            IconsToggle.IsChecked = visible == false;
            IconsStatus.Text = visible.HasValue
                ? visible.Value ? "当前：显示" : "当前：隐藏"
                : "无法读取桌面图标状态";

            // 用户可能在桌面右键手动改了状态；以实际状态为准，避免下次 Explorer 重启时覆盖。
            if (visible == true && _config.Settings.DesktopIconsHidden)
            {
                _config.Settings.DesktopIconsHidden = false;
                _config.SaveLater();
            }

            BatteryToggle.IsChecked = _battery.Enabled;
            SyncBatterySettingsUi();

            HotkeyToggle.IsChecked = _hotkey.Enabled;
            HotkeyChangeButton.Content = "修改";
            HotkeyChord.Text = _hotkey.Label;
            HotkeyStatus.Text = !_hotkey.Enabled
                ? "已关闭"
                : _hotkey.IsRegistered
                    ? "随时可用"
                    : _hotkey.LastError ?? "未注册";

            DataPathText.Text = AppPaths.DataDirectory;
            DataPathText.ToolTip = AppPaths.DataDirectory;
        }
        finally
        {
            _settingsRefreshing = false;
        }

        CustomColorsPanel.Visibility = _theme.Mode == ThemeMode.Custom
            ? Visibility.Visible
            : Visibility.Collapsed;
        RefreshCustomColorUi();

        SettingsLayer.Visibility = Visibility.Visible;
    }

    private void CloseSettings(bool restoreFocus)
    {
        CloseColorPicker();
        CancelHotkeyCapture();
        SettingsLayer.Visibility = Visibility.Collapsed;

        if (restoreFocus && IsVisible)
        {
            SearchBox.Focus();
        }
    }

    private void SettingsBack_Click(object sender, RoutedEventArgs e)
    {
        CloseSettings(restoreFocus: true);
    }

    private void ThemeRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (_settingsRefreshing)
        {
            return;
        }

        if (sender is RadioButton { Tag: string tag } &&
            Enum.TryParse<ThemeMode>(tag, ignoreCase: true, out var mode))
        {
            _theme.SetMode(mode);
            CustomColorsPanel.Visibility = mode == ThemeMode.Custom
                ? Visibility.Visible
                : Visibility.Collapsed;
            RefreshCustomColorUi();
        }
    }

    private void RefreshCustomColorUi()
    {
        var foreground = _theme.CustomForeground;
        var background = _theme.CustomBackground;

        CustomBackgroundSwatch.Background = new SolidColorBrush(background);
        CustomForegroundSwatch.Background = new SolidColorBrush(foreground);

        if (!CustomBackgroundHex.IsKeyboardFocused)
        {
            CustomBackgroundHex.Text = ColorUtil.ToHex(background);
        }

        if (!CustomForegroundHex.IsKeyboardFocused)
        {
            CustomForegroundHex.Text = ColorUtil.ToHex(foreground);
        }

        var ratio = ColorUtil.ContrastRatio(foreground, background);
        CustomContrastText.Text =
            $"前景/背景对比度 {ratio:0.0}:1" + (ratio < 4.5 ? "（偏低）" : string.Empty);
    }

    private void ApplyCustomColors(Color foreground, Color background)
    {
        _settingsRefreshing = true;
        ThemeCustomRadio.IsChecked = true;
        _settingsRefreshing = false;
        CustomColorsPanel.Visibility = Visibility.Visible;

        _theme.SetCustomColors(foreground, background);
        RefreshCustomColorUi();
    }

    private void CustomBackgroundPick_Click(object sender, RoutedEventArgs e)
        => OpenColorPicker(PickerTarget.Background);

    private void CustomForegroundPick_Click(object sender, RoutedEventArgs e)
        => OpenColorPicker(PickerTarget.Foreground);

    private void ColorHex_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box)
        {
            ApplySettingsHex(box);
            e.Handled = true;
        }
    }

    private void ColorHex_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            ApplySettingsHex(box);
        }
    }

    private void ApplySettingsHex(TextBox box)
    {
        if (_settingsRefreshing)
        {
            return;
        }

        var isBackground = ReferenceEquals(box, CustomBackgroundHex);
        if (!ColorUtil.TryParseHex(box.Text, out var color))
        {
            box.Text = ColorUtil.ToHex(
                isBackground ? _theme.CustomBackground : _theme.CustomForeground);
            CustomContrastText.Text = "颜色格式应为 #RRGGBB";
            return;
        }

        var foreground = _theme.CustomForeground;
        var background = _theme.CustomBackground;
        if (isBackground)
        {
            background = color;
        }
        else
        {
            foreground = color;
        }

        ApplyCustomColors(foreground, background);
    }

    private void OpenColorPicker(PickerTarget target)
    {
        _pickerTarget = target;
        _pickerColor = target == PickerTarget.Background
            ? _theme.CustomBackground
            : _theme.CustomForeground;
        (_pickerHue, _pickerSaturation, _pickerValue) = ColorUtil.RgbToHsv(_pickerColor);

        ColorPickerTarget.Text = target == PickerTarget.Background ? "背景色" : "前景色";
        PickerError.Text = string.Empty;
        ColorPickerLayer.Visibility = Visibility.Visible;
        UpdatePickerUi();

        Dispatcher.BeginInvoke(() =>
        {
            if (_pickerTarget is not null)
            {
                PickerHexBox.Focus();
            }
        }, DispatcherPriority.Input);
    }

    private void CloseColorPicker()
    {
        if (ColorPickerLayer.Visibility != Visibility.Visible)
        {
            return;
        }

        _pickerTarget = null;
        _svDragging = false;
        _hueDragging = false;
        ColorPickerLayer.Visibility = Visibility.Collapsed;

        if (IsVisible && SettingsLayer.Visibility == Visibility.Visible)
        {
            SettingsBackButton.Focus();
        }
    }

    private void UpdatePickerUi()
    {
        if (_pickerTarget is null)
        {
            return;
        }

        _pickerColor = ColorUtil.HsvToRgb(_pickerHue, _pickerSaturation, _pickerValue);
        SvHueRect.Fill = new SolidColorBrush(ColorUtil.HsvToRgb(_pickerHue, 1, 1));

        Canvas.SetLeft(SvCrosshair, Math.Clamp(_pickerSaturation * 300 - 4, 0, 292));
        Canvas.SetTop(SvCrosshair, Math.Clamp((1 - _pickerValue) * 150 - 4, 0, 142));
        Canvas.SetLeft(HueMarker, Math.Clamp(_pickerHue / 360 * 300 - 2, 0, 296));

        if (!PickerHexBox.IsKeyboardFocused)
        {
            PickerHexBox.Text = ColorUtil.ToHex(_pickerColor);
        }

        PickerPreview.Background = new SolidColorBrush(_pickerColor);

        var other = _pickerTarget == PickerTarget.Background
            ? _theme.CustomForeground
            : _theme.CustomBackground;
        var ratio = ColorUtil.ContrastRatio(_pickerColor, other);
        PickerContrast.Text =
            $"与{(_pickerTarget == PickerTarget.Background ? "前景" : "背景")}对比度 {ratio:0.0}:1" +
            (ratio < 4.5 ? "（偏低）" : string.Empty);
    }

    private void SvArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _svDragging = true;
        SvArea.CaptureMouse();
        UpdateSvFrom(e.GetPosition(SvArea));
        e.Handled = true;
    }

    private void SvArea_MouseMove(object sender, MouseEventArgs e)
    {
        if (_svDragging && e.LeftButton == MouseButtonState.Pressed)
        {
            UpdateSvFrom(e.GetPosition(SvArea));
        }
    }

    private void SvArea_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_svDragging)
        {
            _svDragging = false;
            SvArea.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void UpdateSvFrom(Point position)
    {
        _pickerSaturation = Math.Clamp(position.X / 300.0, 0, 1);
        _pickerValue = Math.Clamp(1 - position.Y / 150.0, 0, 1);
        UpdatePickerUi();
    }

    private void HueBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _hueDragging = true;
        HueBar.CaptureMouse();
        UpdateHueFrom(e.GetPosition(HueBar));
        e.Handled = true;
    }

    private void HueBar_MouseMove(object sender, MouseEventArgs e)
    {
        if (_hueDragging && e.LeftButton == MouseButtonState.Pressed)
        {
            UpdateHueFrom(e.GetPosition(HueBar));
        }
    }

    private void HueBar_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_hueDragging)
        {
            _hueDragging = false;
            HueBar.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void UpdateHueFrom(Point position)
    {
        _pickerHue = Math.Clamp(position.X / 300.0, 0, 1) * 360;
        UpdatePickerUi();
    }

    private void PickerHex_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ApplyPickerHex();
            e.Handled = true;
        }
    }

    private void PickerHex_LostFocus(object sender, RoutedEventArgs e)
        => ApplyPickerHex();

    private void ApplyPickerHex()
    {
        if (!ColorUtil.TryParseHex(PickerHexBox.Text, out var color))
        {
            PickerError.Text = "#RRGGBB";
            return;
        }

        PickerError.Text = string.Empty;
        (_pickerHue, _pickerSaturation, _pickerValue) = ColorUtil.RgbToHsv(color);
        UpdatePickerUi();
    }

    private void ColorPickerLayer_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, ColorPickerLayer))
        {
            CloseColorPicker();
        }
    }

    private void PickerCancel_Click(object sender, RoutedEventArgs e)
        => CloseColorPicker();

    private void PickerOk_Click(object sender, RoutedEventArgs e)
    {
        if (_pickerTarget is null)
        {
            CloseColorPicker();
            return;
        }

        if (ColorUtil.TryParseHex(PickerHexBox.Text, out var typed))
        {
            _pickerColor = typed;
        }

        var foreground = _theme.CustomForeground;
        var background = _theme.CustomBackground;
        if (_pickerTarget == PickerTarget.Background)
        {
            background = _pickerColor;
        }
        else
        {
            foreground = _pickerColor;
        }

        ApplyCustomColors(foreground, background);
        CloseColorPicker();
    }

    private void AutoStartToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsRefreshing)
        {
            return;
        }

        var enabled = AutoStartToggle.IsChecked == true;
        StartupService.SetEnabled(enabled);
        _config.Settings.AutoStart = enabled;
        _config.SaveLater();
    }

    private void IconsToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsRefreshing)
        {
            return;
        }

        var hide = IconsToggle.IsChecked == true;
        if (!DesktopIconService.SetVisible(!hide, out var detail))
        {
            _settingsRefreshing = true;
            IconsToggle.IsChecked = !hide;
            _settingsRefreshing = false;
            IconsStatus.Text = detail;
            return;
        }

        _config.Settings.DesktopIconsHidden = hide;
        _config.SaveLater();
        IconsStatus.Text = hide ? "当前：隐藏" : "当前：显示";
    }

    private void SyncBatterySettingsUi()
    {
        var enabled = _battery.Enabled;
        BatteryToggle.IsChecked = enabled;
        BatteryStatus.Text = enabled
            ? "已在任务栏托盘区显示原生电池图标"
            : "已关闭";
        BatteryOptionsPanel.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Battery_OptionsChanged(object? sender, EventArgs e)
    {
        if (_closed)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closed)
            {
                return;
            }

            _settingsRefreshing = true;
            try { SyncBatterySettingsUi(); }
            finally { _settingsRefreshing = false; }
        }));
    }

    private void BatteryToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsRefreshing)
        {
            return;
        }

        var enabled = BatteryToggle.IsChecked == true;
        _battery.SetEnabled(enabled);
        _settingsRefreshing = true;
        try { SyncBatterySettingsUi(); }
        finally { _settingsRefreshing = false; }
    }

    private void BatteryTraySettings_Click(object sender, RoutedEventArgs e)
    {
        BatteryTrayIconService.OpenSystemTraySettings();
    }

    private void HotkeyToggle_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsRefreshing)
        {
            return;
        }

        var enable = HotkeyToggle.IsChecked == true;
        if (enable)
        {
            if (!_hotkey.SetEnabled(true))
            {
                _settingsRefreshing = true;
                HotkeyToggle.IsChecked = false;
                _settingsRefreshing = false;
                HotkeyStatus.Text = _hotkey.LastError ?? "注册失败";
                return;
            }

            HotkeyStatus.Text = "随时可用";
        }
        else
        {
            _hotkey.SetEnabled(false);
            HotkeyStatus.Text = "已关闭";
        }

        HotkeyChord.Text = _hotkey.Label;
    }

    private void HotkeyChange_Click(object sender, RoutedEventArgs e)
    {
        _capturingHotkey = true;
        HotkeyChangeButton.Content = "按下组合键…";
        HotkeyStatus.Text = "按新的组合键，Esc 取消";
    }

    private void HandleHotkeyCapture(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CancelHotkeyCapture();
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
            or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin
            or Key.Apps or Key.Capital)
        {
            return;
        }

        uint modifiers = 0;
        var current = Keyboard.Modifiers;
        if ((current & ModifierKeys.Control) != 0) modifiers |= HotkeyService.ModControl;
        if ((current & ModifierKeys.Alt) != 0) modifiers |= HotkeyService.ModAlt;
        if ((current & ModifierKeys.Shift) != 0) modifiers |= HotkeyService.ModShift;

        if (modifiers == 0)
        {
            HotkeyStatus.Text = "至少需要 Ctrl / Alt / Shift 之一";
            return;
        }

        var virtualKey = KeyInterop.VirtualKeyFromKey(key);
        if (virtualKey is <= 0 or > 255)
        {
            HotkeyStatus.Text = "不支持这个按键";
            return;
        }

        if (_hotkey.TryUpdate(modifiers, virtualKey, out var error))
        {
            _capturingHotkey = false;
            HotkeyChangeButton.Content = "修改";
            HotkeyChord.Text = _hotkey.Label;
            HotkeyStatus.Text = _hotkey.Enabled ? "已更新" : "已保存（热键当前关闭）";
            HotkeyToggle.IsChecked = _hotkey.Enabled;
        }
        else
        {
            HotkeyStatus.Text = error;
        }
    }

    private void CancelHotkeyCapture()
    {
        if (!_capturingHotkey)
        {
            return;
        }

        _capturingHotkey = false;
        HotkeyChangeButton.Content = "修改";
        HotkeyChord.Text = _hotkey.Label;
        HotkeyStatus.Text = !_hotkey.Enabled
            ? "已关闭"
            : _hotkey.IsRegistered
                ? "随时可用"
                : _hotkey.LastError ?? "未注册";
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = AppPaths.DataDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
            // 打开资源管理器失败不影响设置页。
        }
    }

    private void SettingsImport_Click(object sender, RoutedEventArgs e)
    {
        CloseSettings(restoreFocus: false);
        _importRequested();
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return null;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
}
