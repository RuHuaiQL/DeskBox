using System.Diagnostics;
using System.Windows.Interop;

namespace DeskBox.Services.Battery;

/// <summary>
/// 聚合多个电量协议，负责去重、稳定排序、后台轮询与设备变更去抖。
/// 所有设备访问都在后台线程；UI 只订阅 <see cref="Updated"/>。
/// </summary>
public sealed class PeripheralBatteryService : IDisposable
{
    private const int WmDeviceChange = 0x0219;
    private const int DbtDevNodesChanged = 0x0007;
    private const int DbtDeviceArrival = 0x8000;
    private const int DbtDeviceRemoveComplete = 0x8004;
    private static readonly IntPtr HwndMessage = new(-3);

    private readonly IReadOnlyList<IPeripheralBatteryProvider> _providers;
    private readonly Func<int> _pollSeconds;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private HwndSource? _deviceSource;
    private CancellationTokenSource? _debounce;

    public event EventHandler? Updated;

    public PeripheralBatteryService(
        IReadOnlyList<IPeripheralBatteryProvider> providers,
        Func<int> pollSeconds)
    {
        _providers = providers;
        _pollSeconds = pollSeconds;
    }

    public IReadOnlyList<PeripheralBattery> Devices { get; private set; } =
        Array.Empty<PeripheralBattery>();

    public bool IsRunning => _cts is not null;

    public void Start()
    {
        if (_cts is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        CreateDeviceChangeWindow();
        var token = _cts.Token;
        _loop = Task.Run(() => PollLoopAsync(token), token);
    }

    public void Stop()
    {
        var cts = _cts;
        _cts = null;
        try { cts?.Cancel(); } catch (Exception) { }
        try { cts?.Dispose(); } catch (Exception) { }

        _debounce?.Cancel();
        _debounce?.Dispose();
        _debounce = null;

        if (_deviceSource is not null)
        {
            try { _deviceSource.RemoveHook(WndProc); } catch (Exception) { }
            try { _deviceSource.Dispose(); } catch (Exception) { }
            _deviceSource = null;
        }

        Devices = Array.Empty<PeripheralBattery>();
        Updated?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>立即刷新（弹窗刷新按钮）。</summary>
    public async Task RefreshNowAsync()
    {
        var cts = _cts;
        if (cts is null)
        {
            return;
        }

        try
        {
            await RefreshAsync(force: true, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // 已停止。
        }
    }

    private async Task PollLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RefreshAsync(force: true, cancellationToken);
            while (!cancellationToken.IsCancellationRequested)
            {
                var seconds = Math.Clamp(_pollSeconds(), 15, 600);
                await Task.Delay(TimeSpan.FromSeconds(seconds), cancellationToken);
                await RefreshAsync(force: false, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            // 正常停止。
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery] 轮询停止: {ex.Message}");
        }
    }

    private async Task RefreshAsync(bool force, CancellationToken cancellationToken)
    {
        if (!await _refreshGate.WaitAsync(0, cancellationToken))
        {
            return;
        }

        try
        {
            var tasks = _providers.Select(provider =>
                ReadProviderAsync(provider, cancellationToken)).ToArray();
            var results = await Task.WhenAll(tasks);
            cancellationToken.ThrowIfCancellationRequested();

            var merged = Merge(results.SelectMany(r => r));
            // 语义对比忽略 LastUpdated，避免 60s 轮询在电量未变化时反复触发 UI 重绘与闪烁。
            var changed = force || !PeripheralBattery.SequenceSemanticEquals(Devices, merged);
            Devices = merged;
            if (changed)
            {
                Updated?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery] 刷新失败: {ex.Message}");
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    private static async Task<IReadOnlyList<PeripheralBattery>> ReadProviderAsync(
        IPeripheralBatteryProvider provider, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            return await provider.ReadAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery] {provider.Name} 失败: {ex.Message}");
            return Array.Empty<PeripheralBattery>();
        }
    }

    internal static IReadOnlyList<PeripheralBattery> Merge(
        IEnumerable<PeripheralBattery> devices)
    {
        var byId = new Dictionary<string, PeripheralBattery>(StringComparer.OrdinalIgnoreCase);
        foreach (var device in devices)
        {
            if (string.IsNullOrWhiteSpace(device.Id) || device.Percent is < 0 or > 100)
            {
                continue;
            }

            if (!byId.TryGetValue(device.Id, out var existing))
            {
                byId[device.Id] = device;
                continue;
            }

            var preferred = device.SourcePriority > existing.SourcePriority
                ? device
                : existing;
            var other = ReferenceEquals(preferred, device) ? existing : device;
            var name = IsBetterName(device.Name, existing.Name) ? device.Name : existing.Name;

            // 有电量的来源优先；没有电量的“在线设备”只用于补齐名称/连接状态。
            var best = preferred.HasBattery
                ? preferred
                : other.HasBattery
                    ? other
                    : preferred;

            byId[device.Id] = best with
            {
                Name = name,
                IsCharging = best.HasBattery &&
                             (preferred.IsCharging || other.IsCharging),
                LastUpdated = preferred.LastUpdated > other.LastUpdated
                    ? preferred.LastUpdated
                    : other.LastUpdated,
            };
        }

        return byId.Values
            .OrderBy(d => d.IsLow ? 0 : 1)
            .ThenBy(d => (int)d.Kind)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool IsBetterName(string? candidate, string? current)
    {
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(current))
        {
            return true;
        }

        static bool Generic(string name) =>
            name.Contains("GATT", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("通用属性", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("HID-compliant", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("符合 HID", StringComparison.OrdinalIgnoreCase);

        return Generic(current) && !Generic(candidate);
    }

    private void CreateDeviceChangeWindow()
    {
        try
        {
            var parameters = new HwndSourceParameters("DeskBoxBatteryNotify")
            {
                Width = 1,
                Height = 1,
                WindowStyle = 0,
                ExtendedWindowStyle = 0x00000080, // WS_EX_TOOLWINDOW
                ParentWindow = HwndMessage,
            };
            _deviceSource = new HwndSource(parameters);
            _deviceSource.AddHook(WndProc);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery] 设备变更监听失败: {ex.Message}");
            _deviceSource = null;
        }
    }

    private IntPtr WndProc(
        IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmDeviceChange)
        {
            return IntPtr.Zero;
        }

        var eventType = wParam.ToInt32();
        if (eventType is not (DbtDevNodesChanged or DbtDeviceArrival or DbtDeviceRemoveComplete))
        {
            return IntPtr.Zero;
        }

        var cts = _cts;
        if (cts is null)
        {
            return IntPtr.Zero;
        }

        _debounce?.Cancel();
        _debounce?.Dispose();
        var debounce = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        _debounce = debounce;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(1500, debounce.Token);
                if (!debounce.IsCancellationRequested)
                {
                    await RefreshAsync(force: true, debounce.Token);
                }
            }
            catch (OperationCanceledException)
            {
                // 新的设备事件覆盖了本次刷新。
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Battery] 设备变更刷新失败: {ex.Message}");
            }
        }, CancellationToken.None);

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Stop();
        _refreshGate.Dispose();
    }
}
