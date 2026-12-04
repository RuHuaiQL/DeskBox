using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskBox.Services.Battery;

/// <summary>
/// 通过 PnP/SetupAPI 读取 DEVPKEY_Bluetooth_Battery。
/// 覆盖经典蓝牙与部分 BLE 设备；只读枚举，不长期持有设备句柄。
/// </summary>
public sealed class PnpBatteryProvider : IPeripheralBatteryProvider
{
    private static readonly Guid BluetoothClassGuid =
        new("e0cbf06c-cd8b-4647-bb8a-263b43f0f974");
    private static readonly Guid HidClassGuid =
        new("745a17a0-74d3-11d0-b6fe-00a0c90f57da");

    private static readonly DEVPROPKEY BluetoothBatteryKey = new()
    {
        fmtid = new Guid("104ea319-6ee2-4701-bd47-8ddbf425bbe5"),
        pid = 2,
    };

    private static readonly DEVPROPKEY FriendlyNameKey = new()
    {
        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        pid = 14,
    };

    private static readonly DEVPROPKEY DeviceClassKey = new()
    {
        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        pid = 9,
    };

    private static readonly DEVPROPKEY BluetoothChargingKey = new()
    {
        fmtid = new Guid("104ea319-6ee2-4701-bd47-8ddbf425bbe5"),
        pid = 3,
    };

    private static readonly DEVPROPKEY ContainerCategoryKey = new()
    {
        fmtid = new Guid("78c34fc8-104a-4aca-9ea4-524d52996e57"),
        pid = 90,
    };

    private const uint DigcfPresent = 0x00000002;
    private const uint DevPropTypeByte = 0x00000003;
    private const uint DevPropTypeUInt32 = 0x00000007;
    private const uint DevPropTypeBoolean = 0x00000011;
    private const uint DevPropTypeString = 0x00000012;
    private const uint DevPropTypeStringList = 0x00002012;
    private const uint DnStarted = 0x00000008;

    public string Name => "PnP";

    public async Task<IReadOnlyList<PeripheralBattery>> ReadAsync(
        CancellationToken cancellationToken)
    {
        // 只保留当前真正连接的设备；DEVPKEY_Bluetooth_Battery 会为已配对的离线设备
        // 保留上次电量，不过滤会把旧键盘/旧鼠标一起显示出来。
        var connected = await BluetoothConnectionProbe.GetConnectedAddressesAsync(
            cancellationToken);

        return await Task.Run<IReadOnlyList<PeripheralBattery>>(() =>
        {
            var found = new List<PeripheralBattery>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            ReadClass(BluetoothClassGuid, connected, found, seen, cancellationToken);
            if (!cancellationToken.IsCancellationRequested)
            {
                ReadClass(HidClassGuid, connected, found, seen, cancellationToken);
            }

            return found;
        }, cancellationToken);
    }

    private static void ReadClass(
        Guid classGuid,
        HashSet<string>? connected,
        List<PeripheralBattery> found,
        HashSet<string> seen,
        CancellationToken cancellationToken)
    {
        IntPtr set = IntPtr.Zero;
        try
        {
            set = SetupDiGetClassDevs(ref classGuid, null, IntPtr.Zero, DigcfPresent);
            if (set == IntPtr.Zero || set == new IntPtr(-1))
            {
                return;
            }

            for (uint index = 0; !cancellationToken.IsCancellationRequested; index++)
            {
                var info = new SP_DEVINFO_DATA
                {
                    cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>(),
                };

                if (!SetupDiEnumDeviceInfo(set, index, ref info))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == 259) // ERROR_NO_MORE_ITEMS
                    {
                        return;
                    }

                    continue;
                }

                try
                {
                    ReadDevice(set, ref info, connected, found, seen, cancellationToken);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Battery/PnP] 跳过设备: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/PnP] 枚举失败: {ex.Message}");
        }
        finally
        {
            if (set != IntPtr.Zero && set != new IntPtr(-1))
            {
                SetupDiDestroyDeviceInfoList(set);
            }
        }
    }

    private static void ReadDevice(
        IntPtr set,
        ref SP_DEVINFO_DATA info,
        HashSet<string>? connected,
        List<PeripheralBattery> found,
        HashSet<string> seen,
        CancellationToken cancellationToken)
    {
        var instanceId = GetInstanceId(set, ref info);
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return;
        }

        if (!IsStarted(instanceId))
        {
            return;
        }

        if (!TryGetByte(set, ref info, BluetoothBatteryKey, out var percent) ||
            percent > 100)
        {
            return;
        }

        var mac = BatteryDeviceClassifier.ExtractMac(instanceId);

        // 连接状态探测可用时，必须以实时连接状态为准。
        // 探测不可用（旧系统/蓝牙服务异常）时保留原有行为，避免完全丢失功能。
        if (connected is not null &&
            (mac is null || !connected.Contains(mac)))
        {
            return;
        }

        var friendlyName = GetString(set, ref info, FriendlyNameKey);
        var className = GetString(set, ref info, DeviceClassKey);
        var containerCategory = GetStringList(set, ref info, ContainerCategoryKey);
        var connection = instanceId.Contains("BTHLE", StringComparison.OrdinalIgnoreCase) ||
                         instanceId.Contains("BTHLEDEVICE", StringComparison.OrdinalIgnoreCase)
            ? PeripheralConnection.BluetoothLe
            : PeripheralConnection.BluetoothClassic;

        var name = string.IsNullOrWhiteSpace(friendlyName)
            ? instanceId
            : friendlyName;

        var kind = BatteryDeviceClassifier.ClassifyContainer(
            containerCategory, name, className, connection);
        var charging = TryGetBoolean(
            set, ref info, BluetoothChargingKey, out var isCharging) && isCharging;

        var id = mac is not null ? $"bt:{mac}" : $"pnp:{instanceId.ToLowerInvariant()}";
        if (!seen.Add(id))
        {
            return;
        }

        found.Add(new PeripheralBattery(
            id,
            name,
            kind,
            percent,
            charging,
            connection,
            BatterySource.BluetoothPnp,
            DateTimeOffset.Now));
    }

    private static string? GetInstanceId(IntPtr set, ref SP_DEVINFO_DATA info)
    {
        var buffer = new StringBuilder(512);
        if (SetupDiGetDeviceInstanceId(
                set, ref info, buffer, buffer.Capacity, out var required))
        {
            return buffer.ToString();
        }

        if (required <= 0)
        {
            return null;
        }

        buffer = new StringBuilder(required + 1);
        return SetupDiGetDeviceInstanceId(
            set, ref info, buffer, buffer.Capacity, out _)
            ? buffer.ToString()
            : null;
    }

    private static string? GetString(
        IntPtr set, ref SP_DEVINFO_DATA info, DEVPROPKEY key)
    {
        var buffer = new byte[1024];
        if (!SetupDiGetDeviceProperty(
                set, ref info, ref key, out var type, buffer, buffer.Length,
                out var required, 0) ||
            type != DevPropTypeString ||
            required <= 0)
        {
            return null;
        }

        return Encoding.Unicode.GetString(buffer, 0, Math.Min(required, buffer.Length))
            .TrimEnd('\0')
            .Trim();
    }

    private static string? GetStringList(
        IntPtr set, ref SP_DEVINFO_DATA info, DEVPROPKEY key)
    {
        var buffer = new byte[2048];
        if (!SetupDiGetDeviceProperty(
                set, ref info, ref key, out var type, buffer, buffer.Length,
                out var required, 0) ||
            (type != DevPropTypeStringList && type != DevPropTypeString) ||
            required <= 0)
        {
            return null;
        }

        var text = Encoding.Unicode.GetString(
            buffer, 0, Math.Min(required, buffer.Length));
        var parts = text
            .Split('\0', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 0 ? null : string.Join(";", parts);
    }

    private static bool TryGetBoolean(
        IntPtr set, ref SP_DEVINFO_DATA info, DEVPROPKEY key, out bool value)
    {
        value = false;
        var buffer = new byte[16];
        if (!SetupDiGetDeviceProperty(
                set, ref info, ref key, out var type, buffer, buffer.Length,
                out var required, 0) ||
            required <= 0)
        {
            return false;
        }

        if (type == DevPropTypeBoolean && required >= 1)
        {
            value = buffer[0] != 0;
            return true;
        }

        if (type == DevPropTypeUInt32 && required >= 4)
        {
            value = BitConverter.ToInt32(buffer, 0) != 0;
            return true;
        }

        return false;
    }

    private static bool TryGetByte(
        IntPtr set, ref SP_DEVINFO_DATA info, DEVPROPKEY key, out int value)
    {
        value = 0;
        var buffer = new byte[16];
        if (!SetupDiGetDeviceProperty(
                set, ref info, ref key, out var type, buffer, buffer.Length,
                out var required, 0) ||
            required <= 0)
        {
            return false;
        }

        if (type == DevPropTypeByte)
        {
            value = buffer[0];
            return true;
        }

        if (type == DevPropTypeUInt32 && required >= 4)
        {
            value = BitConverter.ToInt32(buffer, 0);
            return true;
        }

        return false;
    }

    private static bool IsStarted(string instanceId)
    {
        try
        {
            if (CM_Locate_DevNodeW(out var node, instanceId, 0) != 0)
            {
                return false;
            }

            return CM_Get_DevNode_Status(out var status, out _, node, 0) == 0 &&
                   (status & DnStarted) != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVPROPKEY
    {
        public Guid fmtid;
        public uint pid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVINFO_DATA
    {
        public int cbSize;
        public Guid ClassGuid;
        public uint DevInst;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInfo(
        IntPtr deviceInfoSet, uint memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceId(
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        StringBuilder deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceProperty(
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        ref DEVPROPKEY propertyKey, out uint propertyType, byte[] propertyBuffer,
        int propertyBufferSize, out int requiredSize, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Locate_DevNodeW(
        out uint devInst, string deviceId, uint flags);

    [DllImport("cfgmgr32.dll")]
    private static extern int CM_Get_DevNode_Status(
        out uint status, out uint problemNumber, uint devInst, uint flags);
}
