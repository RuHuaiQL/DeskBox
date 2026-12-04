using System.Diagnostics;
using Windows.Devices.Enumeration;
using Windows.Devices.HumanInterfaceDevice;
using Windows.Storage;
using Windows.Storage.Streams;

namespace DeskBox.Services.Battery;

/// <summary>
/// Logitech Unifying / Bolt HID++ 2.0 电池适配器（best-effort）。
/// 读取 0x1000 Battery Level Status 或 0x1004 Unified Battery；
/// 不支持的接收器/设备会静默跳过。
/// </summary>
public sealed class LogitechHidppBatteryProvider : IPeripheralBatteryProvider
{
    private const ushort LogitechVendorId = 0x046D;

    public string Name => "Logitech HID++";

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
            var selector = HidDevice.GetDeviceSelector(0xFF00, 0x0001);
            var infos = await DeviceInformation.FindAllAsync(selector)
                .AsTask(cancellationToken);

            foreach (var info in infos)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var devices = await ReadReceiverAsync(info, cancellationToken);
                    found.AddRange(devices);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Battery/HID++] {info.Name}: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/HID++] 枚举失败: {ex.Message}");
        }

        return found;
    }

    private static async Task<IReadOnlyList<PeripheralBattery>> ReadReceiverAsync(
        DeviceInformation info, CancellationToken cancellationToken)
    {
        var found = new List<PeripheralBattery>();
        HidDevice? device = null;
        try
        {
            device = await HidDevice.FromIdAsync(info.Id, FileAccessMode.ReadWrite)
                .AsTask(cancellationToken);
            if (device is null || device.VendorId != LogitechVendorId)
            {
                return found;
            }

            for (byte index = 1; index <= 6; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // HID++ 2.0 必须针对每个无线设备槽位（1..6）独立查询 feature index，
                // 而不是向接收器 0xFF 查询；feature ID 采用大端字节序。
                var unifiedFeature = await GetFeatureIndexAsync(device, index, 0x1004, cancellationToken);
                var levelFeature = unifiedFeature == 0
                    ? await GetFeatureIndexAsync(device, index, 0x1000, cancellationToken)
                    : (byte)0;

                var isUnified = unifiedFeature != 0;
                var feature = isUnified ? unifiedFeature : levelFeature;
                if (feature == 0)
                {
                    continue;
                }

                // 0x1004 get_status = function 1 (0x10); 0x1000 getBatteryLevelStatus = function 0 (0x00)
                byte functionByte = isUnified ? (byte)0x10 : (byte)0x00;
                var response = await TransactAsync(
                    device, index, feature, functionByte, cancellationToken);
                if (response is null || response.Length < 7)
                {
                    continue;
                }

                var percent = response[4];
                if (percent > 100)
                {
                    continue;
                }

                var status = response[6];
                var charging = isUnified
                    ? status is 1 or 2 or 3
                    : status is 1 or 2;
                var id = $"hidpp:{BatteryDeviceClassifier.NormalizeName(info.Id)}:{index}";

                found.Add(new PeripheralBattery(
                    id,
                    $"罗技设备 {index}",
                    PeripheralDeviceKind.Generic,
                    percent,
                    charging,
                    PeripheralConnection.UsbReceiver,
                    BatterySource.LogitechHidpp,
                    DateTimeOffset.Now));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/HID++] 接收器读取失败: {ex.Message}");
        }
        finally
        {
            try { device?.Dispose(); } catch (Exception) { }
        }

        return found;
    }

    private static async Task<byte> GetFeatureIndexAsync(
        HidDevice device, byte deviceIndex, ushort featureId, CancellationToken cancellationToken)
    {
        var response = await TransactAsync(
            device,
            deviceIndex,
            0x00,
            0x00,
            cancellationToken,
            (byte)(featureId >> 8),
            (byte)(featureId & 0xFF));
        return response is { Length: >= 5 } ? response[4] : (byte)0;
    }

    private static async Task<byte[]?> TransactAsync(
        HidDevice device,
        byte deviceIndex,
        byte featureIndex,
        byte function,
        CancellationToken cancellationToken,
        params byte[] extra)
    {
        var missing = await TransactCoreAsync(
            device, 0x10, deviceIndex, featureIndex, function, cancellationToken, extra);
        if (missing is not null)
        {
            return missing;
        }

        return await TransactCoreAsync(
            device, 0x11, deviceIndex, featureIndex, function, cancellationToken, extra);
    }

    private static async Task<byte[]?> TransactCoreAsync(
        HidDevice device,
        byte reportId,
        byte deviceIndex,
        byte featureIndex,
        byte function,
        CancellationToken cancellationToken,
        byte[] extra)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(350));

        var payload = new byte[reportId == 0x11 ? 20 : 7];
        payload[0] = reportId;
        payload[1] = deviceIndex;
        payload[2] = featureIndex;
        payload[3] = function;
        for (var i = 0; i < extra.Length && 4 + i < payload.Length; i++)
        {
            payload[4 + i] = extra[i];
        }

        var completion = new TaskCompletionSource<byte[]>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        void OnInput(HidDevice sender, HidInputReportReceivedEventArgs args)
        {
            try
            {
                var buffer = args.Report.Data;
                var bytes = new byte[buffer.Length];
                using var reader = DataReader.FromBuffer(buffer);
                reader.ReadBytes(bytes);
                if (bytes.Length >= 4 &&
                    bytes[0] == reportId &&
                    bytes[1] == deviceIndex)
                {
                    completion.TrySetResult(bytes);
                }
            }
            catch (Exception)
            {
                // 忽略格式不匹配的输入报告。
            }
        }

        device.InputReportReceived += OnInput;
        try
        {
            var report = device.CreateOutputReport(reportId);
            using var writer = new DataWriter();
            writer.WriteBytes(payload);
            report.Data = writer.DetachBuffer();
            var sent = await device.SendOutputReportAsync(report).AsTask(timeout.Token);
            if (sent == 0)
            {
                return null;
            }

            var completed = await Task.WhenAny(
                completion.Task,
                Task.Delay(Timeout.InfiniteTimeSpan, timeout.Token));
            return completed == completion.Task ? await completion.Task : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/HID++] 事务失败: {ex.Message}");
            return null;
        }
        finally
        {
            device.InputReportReceived -= OnInput;
        }
    }
}
