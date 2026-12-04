using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeskBox.Services;

namespace DeskBox.Views;

public partial class BallWindow : Window
{
    private const int WmDisplayChange = 0x007E;
    private const int WmDpiChanged = 0x02E0;

    private readonly ConfigService _config;
    private readonly Action _togglePanel;
    private HwndSource? _source;

    private bool _pressed;
    private bool _dragging;
    private WindowPlacement.POINT _startCursor;
    private int _startLeft;
    private int _startTop;
    private double _threshold;

    /// <summary>当前停靠边缘：right / left / top / bottom。</summary>
    public string DockEdge { get; private set; }

    public event EventHandler? PositionChanged;

    /// <summary>吸附到新的边缘（或显示器变化后重新定位）时触发。</summary>
    public event EventHandler? DockChanged;

    public BallWindow(
        ThemeService theme,
        ConfigService config,
        Action togglePanel,
        Action exitApp,
        Action importFromDesktop,
        Func<bool> batteryEnabled,
        Action<bool> setBatteryEnabled)
    {
        _config = config;
        _togglePanel = togglePanel;
        DockEdge = WindowPlacement.NormalizeEdge(config.Settings.BallEdge);

        InitializeComponent();

        ContextMenu = ShellMenu.Build(
            theme, config, togglePanel, exitApp, importFromDesktop,
            batteryEnabled, setBatteryEnabled);

        SourceInitialized += OnSourceInitialized;
        Loaded += OnLoaded;
        Closed += (_, _) =>
        {
            if (_source is not null)
            {
                _source.RemoveHook(WndProc);
                _source = null;
            }
        };
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        WindowPlacement.PlaceBall(this, DockEdge, _config.Settings.BallTopRatio);

        var hwnd = new WindowInteropHelper(this).Handle;
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Show() 之后 DPI 才稳定，此时再定位一次并淡入。
        WindowPlacement.PlaceBall(this, DockEdge, _config.Settings.BallTopRatio);
        BeginAnimation(
            UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is WmDisplayChange or WmDpiChanged)
        {
            Dispatcher.BeginInvoke(() =>
            {
                WindowPlacement.PlaceBall(this, DockEdge, _config.Settings.BallTopRatio);
                PositionChanged?.Invoke(this, EventArgs.Empty);
                DockChanged?.Invoke(this, EventArgs.Empty);
            });
        }

        return IntPtr.Zero;
    }

    private void Ball_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        _startCursor = WindowPlacement.GetCursorPosition();
        var rect = WindowPlacement.GetWindowBounds(this);
        _startLeft = rect.Left;
        _startTop = rect.Top;
        _threshold = 4 * WindowPlacement.GetScale(hwnd);
        _pressed = true;
        _dragging = false;

        CaptureMouse();
        e.Handled = true;
    }

    private void Ball_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_pressed)
        {
            return;
        }

        var cursor = WindowPlacement.GetCursorPosition();
        var deltaX = cursor.X - _startCursor.X;
        var deltaY = cursor.Y - _startCursor.Y;
        if (!_dragging &&
            Math.Abs(deltaX) < _threshold &&
            Math.Abs(deltaY) < _threshold)
        {
            return;
        }

        _dragging = true;
        WindowPlacement.SetBallPosition(this, _startLeft + deltaX, _startTop + deltaY);
        PositionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Ball_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed)
        {
            return;
        }

        _pressed = false;
        ReleaseMouseCapture();

        if (_dragging)
        {
            _dragging = false;

            // 松手后吸附到最近屏幕边缘，并记住沿边缘的位置。
            var (edge, ratio) = WindowPlacement.SnapBall(this);
            DockEdge = edge;
            _config.Settings.BallEdge = edge;
            _config.Settings.BallTopRatio = ratio;
            _config.SaveLater();
            PositionChanged?.Invoke(this, EventArgs.Empty);
            DockChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            _togglePanel();
        }

        e.Handled = true;
    }

    public void ShowShellMenu()
    {
        if (ContextMenu is not { } menu)
        {
            return;
        }

        menu.PlacementTarget = this;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }
}
