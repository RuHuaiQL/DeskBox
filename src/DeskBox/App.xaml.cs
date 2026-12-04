using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using DeskBox.Services;
using DeskBox.Services.Battery;
using DeskBox.Views;

namespace DeskBox;

public partial class App : Application
{
    public App()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
    }

    private static void OnDispatcherUnhandledException(
        object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            var path = Path.Combine(AppPaths.DataDirectory, "crash.log");
            File.WriteAllText(
                path,
                $"{DateTime.Now:O}{Environment.NewLine}{e.Exception}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // 记录失败时忽略。
        }

        MessageBox.Show(
            "DeskBox 遇到错误，详情已写入 data\\crash.log。",
            "DeskBox",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private SingleInstanceService? _singleInstance;
    private ConfigService? _config;
    private ThemeService? _theme;
    private LibraryService? _library;
    private BallWindow? _ball;
    private PanelWindow? _panel;
    private ImportWindow? _importWindow;
    private TrayIconService? _tray;
    private HotkeyService? _hotkey;
    private BatteryWidgetService? _battery;
    private FullscreenWatcher? _fullscreen;
    private DispatcherTimer? _fullscreenRestoreTimer;
    private ExplorerRestartWatcher? _explorerWatcher;
    private DispatcherTimer? _iconRestoreTimer;
    private int _iconRestoreAttempts;
    private bool _exiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        // 内存优先：WPF 硬件加速会常驻数十 MB 的 D3D 资源。
        // 这个应用的 UI 面积很小，软件渲染足以流畅运行，且空闲 CPU 仍为 0。
        // 需要对比时可加 --hardware 启动参数。
        var forceHardware = e.Args.Any(
            a => string.Equals(a, "--hardware", StringComparison.OrdinalIgnoreCase));
        System.Windows.Media.RenderOptions.ProcessRenderMode = forceHardware
            ? System.Windows.Interop.RenderMode.Default
            : System.Windows.Interop.RenderMode.SoftwareOnly;

        base.OnStartup(e);

        if (e.Args.Any(a => string.Equals(a, "--m1b-test", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = M1BVerifier.Run();
            Shutdown(exitCode);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--m3-test", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = M3Verifier.Run();
            Shutdown(exitCode);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--m4-test", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = M4Verifier.Run();
            Shutdown(exitCode);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--m5-test", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = M5Verifier.Run();
            Shutdown(exitCode);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--m6-test", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = M6Verifier.Run();
            Shutdown(exitCode);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--m7-test", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = M7Verifier.Run();
            Shutdown(exitCode);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--m8-test", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = M8Verifier.Run();
            Shutdown(exitCode);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--m9-test", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = M9Verifier.Run();
            Shutdown(exitCode);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--m10-test", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = M10Verifier.Run();
            Shutdown(exitCode);
            return;
        }

        if (e.Args.Any(a => string.Equals(a, "--icon-state", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var visible = DesktopIconService.TryGetVisible(out var iconDetail);
            var statePath = Path.Combine(Path.GetTempPath(), "deskbox-icon-state.txt");
            File.WriteAllText(
                statePath,
                $"visible={(visible.HasValue ? (visible.Value ? "true" : "false") : "unknown")}{Environment.NewLine}" +
                $"detail={iconDetail}{Environment.NewLine}");
            Shutdown(visible.HasValue ? 0 : 2);
            return;
        }

        _singleInstance = new SingleInstanceService();
        if (!_singleInstance.TryAcquire())
        {
            _singleInstance.NotifyExisting();
            Shutdown();
            return;
        }

        _config = new ConfigService();
        _theme = new ThemeService(_config);
        _theme.Initialize();

        _config.Settings.AutoStart = StartupService.IsEnabled();
        _library = new LibraryService(AppPaths.DataDirectory);

        // 一次性补加「系统工具」分类；用户删除后不再重建。
        if (!_config.Settings.SystemToolsSeeded)
        {
            try
            {
                _library.SeedSystemTools(SystemToolCatalog.Resolve());
                _config.Settings.SystemToolsSeeded = true;
                _config.SaveNow();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DeskBox] 系统工具分类创建失败：{ex}");
            }
        }

        _battery = new BatteryWidgetService(_config);
        _battery.Initialize();

        _ball = new BallWindow(
            _theme, _config, TogglePanel, ExitApp, ShowImportWizard,
            () => _battery?.Enabled == true,
            enabled => _battery?.SetEnabled(enabled));
        _ball.PositionChanged += (_, _) => _panel?.Reposition(_ball, _ball.DockEdge);
        _ball.DockChanged += (_, _) => _fullscreen?.Refresh();
        _ball.Show();

        _theme.Attach(_ball);
        _singleInstance.Attach(_ball, ShowPanel);

        _hotkey = new HotkeyService(_ball, _config, TogglePanel);
        _fullscreen = new FullscreenWatcher(_ball, OnFullscreenChanged);
        _fullscreenRestoreTimer = new DispatcherTimer
        {
            // 球已被全屏应用隐藏时才运行，用于兜底恢复（不参与正常空闲）。
            Interval = TimeSpan.FromMilliseconds(3000),
        };
        _fullscreenRestoreTimer.Tick += (_, _) => _fullscreen?.Refresh();

        _tray = new TrayIconService(_ball, TogglePanel, () => _ball.ShowShellMenu());
        _explorerWatcher = new ExplorerRestartWatcher(_ball, OnExplorerRestarted);

        _iconRestoreTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1200),
        };
        _iconRestoreTimer.Tick += IconRestoreTimer_Tick;

        if (!_config.Settings.FirstRunCompleted)
        {
            Dispatcher.BeginInvoke(
                new Action(ShowImportWizard),
                DispatcherPriority.ApplicationIdle);
        }
    }

    private void TogglePanel()
    {
        if (_panel is { IsVisible: true })
        {
            _panel.HidePanel();
            return;
        }

        ShowPanel();
    }

    private void ShowPanel()
    {
        if (_ball is null || _theme is null || _library is null ||
            _config is null || _hotkey is null)
        {
            return;
        }

        _panel ??= new PanelWindow(
            _theme, _config, _library, _hotkey, ShowImportWizard,
            _battery ?? throw new InvalidOperationException("外设电量模块未初始化"));
        _panel.ShowPanel(_ball, _ball.DockEdge);
    }

    private void ShowImportWizard()
    {
        if (_importWindow is { IsVisible: true })
        {
            _importWindow.Activate();
            return;
        }

        if (_library is null || _config is null || _theme is null)
        {
            return;
        }

        _panel?.HideImmediately();

        var window = new ImportWindow(_library, _config, _theme);
        _importWindow = window;
        try
        {
            window.ShowDialog();
        }
        finally
        {
            _importWindow = null;
        }

        if (window.ImportedAny)
        {
            ShowPanel();
        }
    }

    private void OnExplorerRestarted()
    {
        _battery?.OnExplorerRestarted();

        if (_config?.Settings.DesktopIconsHidden != true)
        {
            return;
        }

        _iconRestoreAttempts = 0;
        _iconRestoreTimer?.Stop();
        _iconRestoreTimer?.Start();
    }

    private void IconRestoreTimer_Tick(object? sender, EventArgs e)
    {
        _iconRestoreTimer?.Stop();

        if (DesktopIconService.SetVisible(false, out _))
        {
            _iconRestoreAttempts = 0;
            return;
        }

        if (++_iconRestoreAttempts < 4)
        {
            _iconRestoreTimer?.Start();
        }
        else
        {
            _iconRestoreAttempts = 0;
        }
    }

    private void OnFullscreenChanged(bool fullscreen)
    {
        if (_config is null || _ball is null)
        {
            return;
        }

        if (!_config.Settings.HideBallInFullscreen)
        {
            return;
        }

        if (fullscreen)
        {
            _panel?.HideImmediately();
            _ball.Hide();
            _fullscreenRestoreTimer?.Start();
        }
        else
        {
            _fullscreenRestoreTimer?.Stop();

            // 退出全屏时不要从用户正在使用的窗口抢焦点。
            _ball.ShowActivated = false;
            _ball.Show();
            _ball.ShowActivated = true;
        }
    }

    private void ExitApp()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        Cleanup();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Cleanup();
        base.OnExit(e);
    }

    private void Cleanup()
    {
        try { _tray?.Dispose(); } catch (Exception) { /* 退出阶段忽略 */ }
        _tray = null;

        try { _hotkey?.Dispose(); } catch (Exception) { /* 退出阶段忽略 */ }
        _hotkey = null;

        try { _fullscreen?.Dispose(); } catch (Exception) { /* 退出阶段忽略 */ }
        _fullscreen = null;

        _fullscreenRestoreTimer?.Stop();
        _fullscreenRestoreTimer = null;

        try { _explorerWatcher?.Dispose(); } catch (Exception) { /* 退出阶段忽略 */ }
        _explorerWatcher = null;

        _iconRestoreTimer?.Stop();
        _iconRestoreTimer = null;

        try { _singleInstance?.Dispose(); } catch (Exception) { /* 退出阶段忽略 */ }
        _singleInstance = null;

        try { _battery?.Dispose(); } catch (Exception) { /* 退出阶段忽略 */ }
        _battery = null;

        try { _config?.SaveNow(); } catch (Exception) { /* 退出阶段忽略 */ }

        _panel = null;
        _ball = null;
        _theme = null;
        _config = null;
    }
}
