using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace DeskBox.Services;

/// <summary>悬浮球 / 托盘共用的右键菜单。</summary>
public static class ShellMenu
{
    public static ContextMenu Build(
        ThemeService theme,
        ConfigService config,
        Action togglePanel,
        Action exitApp,
        Action importFromDesktop,
        Func<bool> batteryEnabled,
        Action<bool> setBatteryEnabled)
    {
        var menuStyle = (Style)Application.Current.FindResource("ShellContextMenuStyle");
        var itemStyle = (Style)Application.Current.FindResource("ShellMenuItemStyle");
        var separatorStyle = (Style)Application.Current.FindResource("ShellSeparatorStyle");

        var menu = new ContextMenu { Style = menuStyle };

        var openItem = CreateItem("打开面板", itemStyle);
        openItem.Click += (_, _) => togglePanel();

        var hideIconsItem = CreateItem("隐藏桌面图标", itemStyle);
        hideIconsItem.IsCheckable = true;
        hideIconsItem.Click += (_, _) =>
        {
            var visible = DesktopIconService.TryGetVisible(out var detail);
            if (!visible.HasValue)
            {
                Debug.WriteLine($"[DeskBox] 无法读取桌面图标状态: {detail}");
                return;
            }

            if (DesktopIconService.SetVisible(!visible.Value, out var setDetail))
            {
                config.Settings.DesktopIconsHidden = !visible.Value;
                config.SaveLater();
            }
            else
            {
                Debug.WriteLine($"[DeskBox] 切换桌面图标失败: {setDetail}");
            }
        };

        var autoStartItem = CreateItem("开机自启", itemStyle);
        autoStartItem.IsCheckable = true;
        autoStartItem.Click += (_, _) =>
        {
            var enabled = !StartupService.IsEnabled();
            StartupService.SetEnabled(enabled);
            config.Settings.AutoStart = enabled;
            config.SaveLater();
        };

        var batteryItem = CreateItem("外设电量显示", itemStyle);
        batteryItem.IsCheckable = true;
        batteryItem.Click += (_, _) =>
        {
            var enabled = !batteryEnabled();
            setBatteryEnabled(enabled);
            batteryItem.IsChecked = enabled;
        };

        var themeItem = CreateItem($"主题：{theme.Label}", itemStyle);
        themeItem.Click += (_, _) =>
        {
            theme.CycleMode();
            themeItem.Header = $"主题：{theme.Label}";
        };

        var importItem = CreateItem("从桌面导入…", itemStyle);
        importItem.Click += (_, _) => importFromDesktop();

        var dataItem = CreateItem("打开数据目录", itemStyle);
        dataItem.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = AppPaths.DataDirectory,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DeskBox] 打开数据目录失败: {ex.Message}");
            }
        };

        var exitItem = CreateItem("退出 DeskBox", itemStyle);
        exitItem.Click += (_, _) => exitApp();

        menu.Items.Add(openItem);
        menu.Items.Add(new Separator { Style = separatorStyle });
        menu.Items.Add(hideIconsItem);
        menu.Items.Add(autoStartItem);
        menu.Items.Add(batteryItem);
        menu.Items.Add(themeItem);
        menu.Items.Add(importItem);
        menu.Items.Add(dataItem);
        menu.Items.Add(new Separator { Style = separatorStyle });
        menu.Items.Add(exitItem);

        menu.Opened += (_, _) =>
        {
            var visible = DesktopIconService.TryGetVisible(out _);
            hideIconsItem.IsEnabled = visible.HasValue;
            hideIconsItem.IsChecked = visible == false;
            autoStartItem.IsChecked = StartupService.IsEnabled();
            batteryItem.IsChecked = batteryEnabled();
            themeItem.Header = $"主题：{theme.Label}";
        };

        return menu;
    }

    private static MenuItem CreateItem(string header, Style style)
    {
        return new MenuItem
        {
            Header = header,
            Style = style,
        };
    }
}
