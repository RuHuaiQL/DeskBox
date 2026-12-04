using System.Diagnostics;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace DeskBox.Services.Battery;

/// <summary>
/// 查询当前真正处于连接状态的蓝牙/BLE 地址。
/// PnP 的 DEVPKEY_Bluetooth_Battery 会保留“上次连接”的电量，
/// 已配对但离线的设备也会一直存在，因此必须用连接状态过滤，避免显示旧键盘/旧鼠标。
/// </summary>
public static class BluetoothConnectionProbe
{
    /// <returns>已连接地址集合；如果系统不支持读取连接状态则返回 null。</returns>
    public static async Task<HashSet<string>?> GetConnectedAddressesAsync(
        CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return null;
        }

        var addresses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var anyProbeSucceeded = false;

        anyProbeSucceeded |= await TryReadAsync(
            ReadBleAsync, addresses, cancellationToken);
        anyProbeSucceeded |= await TryReadAsync(
            ReadClassicAsync, addresses, cancellationToken);

        return anyProbeSucceeded ? addresses : null;
    }

    private static async Task<bool> TryReadAsync(
        Func<HashSet<string>, CancellationToken, Task> read,
        HashSet<string> addresses,
        CancellationToken cancellationToken)
    {
        try
        {
            await read(addresses, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/BT] 连接状态探测失败: {ex.Message}");
            return false;
        }
    }

    private static async Task ReadBleAsync(
        HashSet<string> addresses,
        CancellationToken cancellationToken)
    {
        var selector = BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(
            BluetoothConnectionStatus.Connected);
        var devices = await DeviceInformation.FindAllAsync(selector)
            .AsTask(cancellationToken);

        foreach (var info in devices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var device = await BluetoothLEDevice.FromIdAsync(info.Id)
                    .AsTask(cancellationToken);
                if (device is { ConnectionStatus: BluetoothConnectionStatus.Connected } &&
                    device.BluetoothAddress != 0)
                {
                    addresses.Add(BatteryDeviceClassifier.FormatMac(
                        device.BluetoothAddress));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Battery/BT] BLE 状态读取失败: {ex.Message}");
            }
        }
    }

    private static async Task ReadClassicAsync(
        HashSet<string> addresses,
        CancellationToken cancellationToken)
    {
        var selector = BluetoothDevice.GetDeviceSelectorFromConnectionStatus(
            BluetoothConnectionStatus.Connected);
        var devices = await DeviceInformation.FindAllAsync(selector)
            .AsTask(cancellationToken);

        foreach (var info in devices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                using var device = await BluetoothDevice.FromIdAsync(info.Id)
                    .AsTask(cancellationToken);
                if (device is { ConnectionStatus: BluetoothConnectionStatus.Connected } &&
                    device.BluetoothAddress != 0)
                {
                    addresses.Add(BatteryDeviceClassifier.FormatMac(
                        device.BluetoothAddress));
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Battery/BT] 经典蓝牙状态读取失败: {ex.Message}");
            }
        }
    }
}
