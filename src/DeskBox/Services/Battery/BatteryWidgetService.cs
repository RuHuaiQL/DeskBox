using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using DeskBox.Views;

namespace DeskBox.Services.Battery;

/// <summary>
/// 外设电量模块的生命周期与任务栏 UI：
/// 管理后台采集服务、任务栏主题自适应、原生系统托盘电池图标与单例详情弹窗。
/// 所有方法在 UI 线程调用。
/// </summary>
public sealed class BatteryWidgetService : IDisposable
{
    private readonly ConfigService _config;

    private TaskbarThemeService? _theme;
    private PeripheralBatteryService? _service;
    private BatteryTrayIconService? _tray;
    private BatteryPopupWindow? _popup;

    private DateTimeOffset _popupHiddenAt;
    private bool _running;
    private bool _disposed;

    public event EventHandler? OptionsChanged;

    public BatteryWidgetService(ConfigService config)
    {
        _config = config;
    }

    public bool Enabled => _config.Settings.PeripheralBatteryEnabled;

    public int HiddenCount => _config.Settings.PeripheralBatteryHiddenIds?.Count ?? 0;

    public void Initialize()
    {
        if (Enabled)
        {
            StartCore();
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (_disposed)
        {
            return;
        }

        _config.Settings.PeripheralBatteryEnabled = enabled;
        _config.SaveLater();

        if (enabled)
        {
            StartCore();
        }
        else
        {
            StopCore();
        }

        OptionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleWiredOverride(string deviceId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(deviceId))
        {
            return;
        }

        var list = _config.Settings.PeripheralBatteryWiredIds ??= new List<string>();
        var raw = _service?.Devices.FirstOrDefault(
            d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));
        var currentlyWired = ApplyWiredOverride(raw)?.IsWired ?? false;

        list.RemoveAll(item =>
            string.Equals(item, deviceId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item, "+" + deviceId, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(item, "-" + deviceId, StringComparison.OrdinalIgnoreCase));

        var nextWired = !currentlyWired;
        if (raw is null || raw.IsWired != nextWired)
        {
            list.Add((nextWired ? "+" : "-") + deviceId);
        }

        _config.SaveLater();
        UpdateUi();
    }

    public void HideDevice(string deviceId)
    {
        if (_disposed || string.IsNullOrWhiteSpace(deviceId))
        {
            return;
        }

        var list = _config.Settings.PeripheralBatteryHiddenIds ??= new List<string>();
        if (!list.Any(id => string.Equals(id, deviceId, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add(deviceId);
            _config.SaveLater();
            UpdateUi();
        }
    }

    public void RestoreHiddenDevices()
    {
        if (_disposed)
        {
            return;
        }

        var list = _config.Settings.PeripheralBatteryHiddenIds;
        if (list is { Count: > 0 })
        {
            list.Clear();
            _config.SaveLater();
            UpdateUi();
        }
    }

    public void OnExplorerRestarted()
    {
        if (_running)
        {
            _tray?.OnExplorerRestarted();
        }
    }

    private PeripheralBatteryService CreateService()
    {
        return new PeripheralBatteryService(
            new IPeripheralBatteryProvider[]
            {
                new PnpBatteryProvider(),
                new BleGattBatteryProvider(),
                new HidBatteryProvider(),
                new LogitechHidppBatteryProvider(),
                new XInputBatteryProvider(),
                new HidInventoryProvider(),
            },
            () => _config.Settings.PeripheralBatteryPollIntervalSeconds);
    }

    private void StartCore()
    {
        if (_running || _disposed)
        {
            return;
        }

        _running = true;

        _theme = new TaskbarThemeService();
        _theme.Changed += OnTaskbarThemeChanged;
        _theme.Start();

        _tray = new BatteryTrayIconService(
            onLeftClick: TogglePopup,
            onRefreshRequested: () => _ = _service?.RefreshNowAsync(),
            onDisableRequested: () => SetEnabled(false));

        _service = CreateService();
        _service.Updated += OnServiceUpdated;
        _service.Start();

        UpdateUi();
    }

    private void StopCore()
    {
        _running = false;
        DisposePopup();

        var service = _service;
        _service = null;
        if (service is not null)
        {
            service.Updated -= OnServiceUpdated;
            try { service.Stop(); } catch (Exception) { }
            try { service.Dispose(); } catch (Exception) { }
        }

        var tray = _tray;
        _tray = null;
        if (tray is not null)
        {
            try { tray.Dispose(); } catch (Exception) { }
        }

        var theme = _theme;
        _theme = null;
        if (theme is not null)
        {
            theme.Changed -= OnTaskbarThemeChanged;
            try { theme.Dispose(); } catch (Exception) { }
        }
    }

    private void OnTaskbarThemeChanged(object? sender, EventArgs e)
    {
        if (!_running || _disposed)
        {
            return;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        dispatcher.BeginInvoke(new Action(UpdateUi), DispatcherPriority.Background);
    }

    private void OnServiceUpdated(object? sender, EventArgs e)
    {
        if (!_running || _disposed)
        {
            return;
        }

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.HasShutdownStarted)
        {
            return;
        }

        dispatcher.BeginInvoke(new Action(UpdateUi), DispatcherPriority.Background);
    }

    private IReadOnlyList<PeripheralBattery> BuildVisibleDevices()
    {
        var raw = _service?.Devices;
        if (raw is null || raw.Count == 0)
        {
            return Array.Empty<PeripheralBattery>();
        }

        var hidden = _config.Settings.PeripheralBatteryHiddenIds;
        var list = new List<PeripheralBattery>(raw.Count);
        foreach (var item in raw)
        {
            if (hidden is { Count: > 0 } &&
                hidden.Any(h => string.Equals(h, item.Id, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            list.Add(ApplyWiredOverride(item)!);
        }

        return list;
    }

    private PeripheralBattery? ApplyWiredOverride(PeripheralBattery? device)
    {
        if (device is null || device.HasBattery)
        {
            return device;
        }

        var overrides = _config.Settings.PeripheralBatteryWiredIds;
        if (overrides is null || overrides.Count == 0)
        {
            return device;
        }

        foreach (var entry in overrides)
        {
            if (string.Equals(entry, device.Id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(entry, "+" + device.Id, StringComparison.OrdinalIgnoreCase))
            {
                return device with { IsWired = true, Connection = PeripheralConnection.Usb };
            }

            if (string.Equals(entry, "-" + device.Id, StringComparison.OrdinalIgnoreCase))
            {
                return device with { IsWired = false, Connection = PeripheralConnection.UsbReceiver };
            }
        }

        return device;
    }

    private void UpdateUi()
    {
        if (!_running || _disposed)
        {
            return;
        }

        var visible = BuildVisibleDevices();
        var primary = visible.FirstOrDefault(d => d.HasBattery) ?? visible.FirstOrDefault();
        var tooltip = BuildTooltip(visible);
        var dark = _theme?.IsDarkTaskbar ?? TaskbarThemeService.DetectIsDarkTaskbar();

        _tray?.Update(primary, tooltip, dark);

        if (_popup is { IsVisible: true })
        {
            var interval = Math.Clamp(_config.Settings.PeripheralBatteryPollIntervalSeconds, 15, 600);
            _popup.SetState(visible, interval, HiddenCount);
        }
    }

    private static string BuildTooltip(IReadOnlyList<PeripheralBattery> devices)
    {
        if (devices.Count == 0)
        {
            return "DeskBox 外设电量\n暂无已连接外设";
        }

        var summary = string.Join(" · ", devices.Take(4).Select(d => $"{d.KindLabel} {d.PercentText}"));
        return $"DeskBox 外设电量\n{summary}";
    }

    private void TogglePopup()
    {
        if (!_running || _disposed || _service is null)
        {
            return;
        }

        // 点击托盘图标收起弹窗时，Deactivated 会在 WM_LBUTTONUP 之前先隐藏弹窗；
        // 350ms 去抖防止同一点击立刻把它重新弹出来。
        if (DateTimeOffset.Now - _popupHiddenAt < TimeSpan.FromMilliseconds(350))
        {
            return;
        }

        if (_popup is { IsVisible: true })
        {
            _popup.HidePopup();
            return;
        }

        EnsurePopup();
        var visible = BuildVisibleDevices();
        var interval = Math.Clamp(_config.Settings.PeripheralBatteryPollIntervalSeconds, 15, 600);
        _popup!.SetState(visible, interval, HiddenCount);

        try
        {
            var (anchorRect, scale) = ResolvePopupAnchor();
            _popup.ShowAboveRect(anchorRect, scale);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery] 弹窗显示失败: {ex.Message}");
            _popup.HidePopup();
        }
    }

    private (WindowPlacement.RECT Rect, double Scale) ResolvePopupAnchor()
    {
        var taskbarAnchor = BatteryTaskbarLocator.Find();
        var scale = taskbarAnchor?.Scale ?? 1.0;

        if (_tray is not null && _tray.TryGetValidIconRect(out var trayRect))
        {
            return (trayRect, scale);
        }

        if (taskbarAnchor is not null &&
            taskbarAnchor.NotifyArea.Width > 0 &&
            taskbarAnchor.NotifyArea.Height > 0)
        {
            return (taskbarAnchor.NotifyArea, scale);
        }

        // 最终兜底：主屏工作区右下角，绝不回落到屏幕左上角 (0, 0)。
        var work = SystemParameters.WorkArea;
        var right = (int)Math.Round(work.Right * scale);
        var bottom = (int)Math.Round(work.Bottom * scale);
        return (new WindowPlacement.RECT
        {
            Left = Math.Max(0, right - 1),
            Top = bottom,
            Right = right,
            Bottom = bottom + 1,
        }, scale);
    }

    private void EnsurePopup()
    {
        if (_popup is not null)
        {
            return;
        }

        _popup = new BatteryPopupWindow(
            () => _service?.RefreshNowAsync() ?? Task.CompletedTask,
            ToggleWiredOverride,
            HideDevice,
            RestoreHiddenDevices);
        _popup.Hidden += (_, _) => _popupHiddenAt = DateTimeOffset.Now;
    }

    private void DisposePopup()
    {
        var popup = _popup;
        _popup = null;
        if (popup is null)
        {
            return;
        }

        popup.ForceClose();
        _popupHiddenAt = DateTimeOffset.Now;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopCore();
    }
}
