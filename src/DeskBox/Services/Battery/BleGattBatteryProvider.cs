using System.Diagnostics;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace DeskBox.Services.Battery;

/// <summary>BLE GATT Battery Service 0x180F / Battery Level 0x2A19。</summary>
public sealed class BleGattBatteryProvider : IPeripheralBatteryProvider
{
    private static readonly Guid BatteryServiceUuid =
        new("0000180f-0000-1000-8000-00805f9b34fb");
    private static readonly Guid BatteryLevelUuid =
        new("00002a19-0000-1000-8000-00805f9b34fb");

    public string Name => "BLE GATT";

    public async Task<IReadOnlyList<PeripheralBattery>> ReadAsync(
        CancellationToken cancellationToken)
    {
        var found = new List<PeripheralBattery>();
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return found;
        }

        try
        {
            var selector = BluetoothLEDevice.GetDeviceSelectorFromConnectionStatus(
                BluetoothConnectionStatus.Connected);
            var devices = await DeviceInformation.FindAllAsync(selector).AsTask(cancellationToken);
            foreach (var info in devices)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var item = await ReadDeviceAsync(info, cancellationToken);
                    if (item is not null)
                    {
                        found.Add(item);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Battery/BLE] {info.Name}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/BLE] 枚举失败: {ex.Message}");
        }

        return found;
    }

    private static async Task<PeripheralBattery?> ReadDeviceAsync(
        DeviceInformation info, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));

        BluetoothLEDevice? device = null;
        GattDeviceService? service = null;
        GattCharacteristic? characteristic = null;
        try
        {
            device = await BluetoothLEDevice.FromIdAsync(info.Id).AsTask(timeout.Token);
            if (device is null ||
                device.ConnectionStatus != BluetoothConnectionStatus.Connected)
            {
                return null;
            }

            var services = await device.GetGattServicesForUuidAsync(
                BatteryServiceUuid, BluetoothCacheMode.Uncached).AsTask(timeout.Token);
            if (services.Status != GattCommunicationStatus.Success)
            {
                services = await device.GetGattServicesForUuidAsync(
                    BatteryServiceUuid, BluetoothCacheMode.Cached).AsTask(timeout.Token);
            }

            if (services.Status != GattCommunicationStatus.Success)
            {
                return null;
            }

            service = services.Services.FirstOrDefault();
            if (service is null)
            {
                return null;
            }

            var characteristics = await service.GetCharacteristicsForUuidAsync(
                BatteryLevelUuid, BluetoothCacheMode.Uncached).AsTask(timeout.Token);
            if (characteristics.Status != GattCommunicationStatus.Success)
            {
                characteristics = await service.GetCharacteristicsForUuidAsync(
                    BatteryLevelUuid, BluetoothCacheMode.Cached).AsTask(timeout.Token);
            }

            characteristic = characteristics.Characteristics.FirstOrDefault();
            if (characteristic is null)
            {
                return null;
            }

            var read = await characteristic.ReadValueAsync(BluetoothCacheMode.Uncached)
                .AsTask(timeout.Token);
            if (read.Status != GattCommunicationStatus.Success)
            {
                read = await characteristic.ReadValueAsync(BluetoothCacheMode.Cached)
                    .AsTask(timeout.Token);
            }

            if (read.Status != GattCommunicationStatus.Success)
            {
                return null;
            }

            using var reader = DataReader.FromBuffer(read.Value);
            var percent = reader.ReadByte();
            if (percent > 100)
            {
                return null;
            }

            var name = string.IsNullOrWhiteSpace(device.Name) ? info.Name : device.Name;
            if (string.IsNullOrWhiteSpace(name))
            {
                name = "蓝牙外设";
            }

            var kind = BatteryDeviceClassifier.ClassifyAppearance(
                device.Appearance.RawValue, name);
            var mac = device.BluetoothAddress != 0
                ? BatteryDeviceClassifier.FormatMac(device.BluetoothAddress)
                : null;
            var id = mac is not null ? $"bt:{mac}" : $"ble:{info.Id.ToLowerInvariant()}";

            return new PeripheralBattery(
                id,
                name,
                kind,
                percent,
                false,
                PeripheralConnection.BluetoothLe,
                BatterySource.BluetoothGatt,
                DateTimeOffset.Now);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/BLE] 读取失败: {ex.Message}");
            return null;
        }
        finally
        {
            try { device?.Dispose(); } catch (Exception) { }
        }
    }
}
