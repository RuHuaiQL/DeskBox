using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskBox.Services.Battery;

/// <summary>
/// 枚举当前连接的外接 USB HID 键鼠（容器 GUID 非系统内置容器），
/// 自动区分普通有线 USB 外设（显示“有线”）与不支持电量读取的 2.4G 接收器（显示“无电量”）。
/// 有真实电量协议时会被同 ID（usb:vid:pid）的高优先级来源覆盖。
/// </summary>
public sealed class HidInventoryProvider : IPeripheralBatteryProvider
{
    private static readonly Guid HidInterfaceGuid =
        new("4d1e55b2-f16f-11cf-88cb-001111000030");

    private static readonly DEVPROPKEY DeviceClassKey = new()
    {
        fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"),
        pid = 9,
    };

    private static readonly DEVPROPKEY ContainerIdKey = new()
    {
        fmtid = new Guid("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c"),
        pid = 2,
    };

    private static readonly DEVPROPKEY BusReportedDescKey = new()
    {
        fmtid = new Guid("540b947e-8b40-45bc-a8a2-6a0b894cbda2"),
        pid = 4,
    };

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint DevPropTypeString = 0x00000012;
    private const uint DevPropTypeGuid = 0x0000000D;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;

    private static readonly Regex VidPidPattern = new(
        @"VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public string Name => "HID 清单";

    public Task<IReadOnlyList<PeripheralBattery>> ReadAsync(
        CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<PeripheralBattery>>(() =>
        {
            var found = new List<PeripheralBattery>();
            var candidates = new Dictionary<string, Candidate>(
                StringComparer.OrdinalIgnoreCase);

            IntPtr set = IntPtr.Zero;
            var interfaceGuid = HidInterfaceGuid;
            try
            {
                set = SetupDiGetClassDevs(
                    ref interfaceGuid, null, IntPtr.Zero,
                    DigcfPresent | DigcfDeviceInterface);
                if (set == IntPtr.Zero || set == new IntPtr(-1))
                {
                    return found;
                }

                for (uint index = 0; !cancellationToken.IsCancellationRequested; index++)
                {
                    var interfaceData = new SP_DEVICE_INTERFACE_DATA
                    {
                        cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>(),
                    };

                    if (!SetupDiEnumDeviceInterfaces(
                            set, IntPtr.Zero, ref interfaceGuid, index, ref interfaceData))
                    {
                        break;
                    }

                    try
                    {
                        ReadInterface(set, ref interfaceData, candidates);
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[Battery/HID清单] 跳过接口: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Battery/HID清单] 枚举失败: {ex.Message}");
            }
            finally
            {
                if (set != IntPtr.Zero && set != new IntPtr(-1))
                {
                    SetupDiDestroyDeviceInfoList(set);
                }
            }

            foreach (var candidate in candidates.Values)
            {
                var kind = ResolveKind(candidate);
                if (kind is not (PeripheralDeviceKind.Mouse or
                    PeripheralDeviceKind.Keyboard))
                {
                    continue;
                }

                var isReceiver = VendorBatteryProtocol.IsLikelyWirelessReceiver(
                    candidate.Vid, candidate.Pid, candidate.Manufacturer, candidate.Product);
                var connection = isReceiver
                    ? PeripheralConnection.UsbReceiver
                    : PeripheralConnection.Usb;

                var name = ResolveDisplayName(candidate, kind, isReceiver);

                found.Add(new PeripheralBattery(
                    $"usb:{candidate.Vid:x4}:{candidate.Pid:x4}",
                    name,
                    kind,
                    0,
                    false,
                    connection,
                    BatterySource.HidInventory,
                    DateTimeOffset.Now,
                    IsWired: !isReceiver,
                    HasBattery: false));
            }

            return found;
        }, cancellationToken);
    }

    private static PeripheralDeviceKind ResolveKind(Candidate candidate)
    {
        // 产品名明确说明设备类型（如 "B87 Keyboard"）时优先按名称判断，
        // 避免带宏鼠标集合的键盘被误判为鼠标。
        var nameKind = BatteryDeviceClassifier.Classify(
            $"{candidate.Manufacturer} {candidate.Product}");
        if (nameKind != PeripheralDeviceKind.Generic)
        {
            return nameKind;
        }

        // 2.4G 接收器常常同时暴露鼠标和键盘集合，默认优先归类为鼠标。
        if (candidate.HasMouseCollection)
        {
            return PeripheralDeviceKind.Mouse;
        }

        if (candidate.HasKeyboardCollection)
        {
            return PeripheralDeviceKind.Keyboard;
        }

        return PeripheralDeviceKind.Generic;
    }

    private static string ResolveDisplayName(
        Candidate candidate, PeripheralDeviceKind kind, bool isReceiver)
    {
        var prod = candidate.Product.Trim();
        var mfg = candidate.Manufacturer.Trim();

        if (prod.Length >= 2)
        {
            if (isReceiver &&
                mfg.Length >= 2 &&
                !prod.Contains(mfg, StringComparison.OrdinalIgnoreCase) &&
                (prod.Equals("2.4G Receiver", StringComparison.OrdinalIgnoreCase) ||
                 prod.Equals("USB Receiver", StringComparison.OrdinalIgnoreCase) ||
                 prod.Equals("Wireless Receiver", StringComparison.OrdinalIgnoreCase)))
            {
                return $"{mfg} {prod}";
            }

            return prod;
        }

        if (mfg.Length >= 2)
        {
            return kind == PeripheralDeviceKind.Mouse
                ? $"{mfg} 鼠标"
                : $"{mfg} 键盘";
        }

        return isReceiver
            ? (kind == PeripheralDeviceKind.Mouse ? "2.4G 无线鼠标" : "2.4G 无线键盘")
            : (kind == PeripheralDeviceKind.Mouse ? "USB 鼠标" : "USB 键盘");
    }

    private static void ReadInterface(
        IntPtr set,
        ref SP_DEVICE_INTERFACE_DATA interfaceData,
        Dictionary<string, Candidate> candidates)
    {
        var info = new SP_DEVINFO_DATA
        {
            cbSize = Marshal.SizeOf<SP_DEVINFO_DATA>(),
        };

        var path = GetInterfacePath(set, ref interfaceData, ref info);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var instanceId = GetInstanceId(set, ref info);
        if (string.IsNullOrWhiteSpace(instanceId) ||
            !instanceId.Contains("VID_", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("BTHLE", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("BTHENUM", StringComparison.OrdinalIgnoreCase) ||
            instanceId.Contains("ACPI", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var match = VidPidPattern.Match(instanceId);
        if (!match.Success ||
            !ushort.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var vid) ||
            !ushort.TryParse(match.Groups[2].Value, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var pid))
        {
            return;
        }

        // 系统/内部 HID 的容器是空 GUID 或全 F，统一排除。
        if (!TryGetGuid(set, ref info, ContainerIdKey, out var container) ||
            container == Guid.Empty ||
            container == new Guid("00000000-0000-0000-FFFF-FFFFFFFFFFFF"))
        {
            return;
        }

        var className = GetString(set, ref info, DeviceClassKey) ?? string.Empty;
        var collectionKind = ClassifyClass(className);
        var (hidMfg, hidProd) = ReadHidStrings(path);
        var busDesc = GetString(set, ref info, BusReportedDescKey);
        var prod = !string.IsNullOrWhiteSpace(hidProd) ? hidProd : (busDesc ?? string.Empty);

        // 过滤明显属于手柄/耳机的 USB HID 设备（手柄由 XInput 负责）。
        var guessedKind = BatteryDeviceClassifier.Classify($"{hidMfg} {prod}", className);
        if (guessedKind is PeripheralDeviceKind.Gamepad or PeripheralDeviceKind.Headset)
        {
            return;
        }

        if (collectionKind == PeripheralDeviceKind.Generic &&
            guessedKind is not (PeripheralDeviceKind.Mouse or PeripheralDeviceKind.Keyboard))
        {
            return;
        }

        var key = $"{vid:x4}:{pid:x4}";
        if (!candidates.TryGetValue(key, out var candidate))
        {
            candidate = new Candidate(vid, pid);
            candidates[key] = candidate;
        }

        if (collectionKind == PeripheralDeviceKind.Mouse)
        {
            candidate.HasMouseCollection = true;
        }
        else if (collectionKind == PeripheralDeviceKind.Keyboard)
        {
            candidate.HasKeyboardCollection = true;
        }

        if (string.IsNullOrWhiteSpace(candidate.Manufacturer) && !string.IsNullOrWhiteSpace(hidMfg))
        {
            candidate.Manufacturer = hidMfg;
        }

        if (string.IsNullOrWhiteSpace(candidate.Product) && !string.IsNullOrWhiteSpace(prod))
        {
            candidate.Product = prod;
        }
    }

    private static (string Manufacturer, string Product) ReadHidStrings(string path)
    {
        // desiredAccess = 0 只读取元数据，即使是被 Windows 独占锁定的键鼠集合也能成功打开。
        var handle = CreateFile(
            path, 0, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            return (string.Empty, string.Empty);
        }

        try
        {
            var mfg = new StringBuilder(256);
            var prod = new StringBuilder(256);
            var mfgText = HidD_GetManufacturerString(handle, mfg, mfg.Capacity * 2)
                ? mfg.ToString().Trim()
                : string.Empty;
            var prodText = HidD_GetProductString(handle, prod, prod.Capacity * 2)
                ? prod.ToString().Trim()
                : string.Empty;
            return (mfgText, prodText);
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static PeripheralDeviceKind ClassifyClass(string className)
    {
        if (className.Contains("Mouse", StringComparison.OrdinalIgnoreCase) ||
            className.Contains("鼠标", StringComparison.OrdinalIgnoreCase))
        {
            return PeripheralDeviceKind.Mouse;
        }

        if (className.Contains("Keyboard", StringComparison.OrdinalIgnoreCase) ||
            className.Contains("键盘", StringComparison.OrdinalIgnoreCase))
        {
            return PeripheralDeviceKind.Keyboard;
        }

        return PeripheralDeviceKind.Generic;
    }

    private static string? GetInterfacePath(
        IntPtr set,
        ref SP_DEVICE_INTERFACE_DATA interfaceData,
        ref SP_DEVINFO_DATA info)
    {
        SetupDiGetDeviceInterfaceDetail(
            set, ref interfaceData, IntPtr.Zero, 0, out var required, ref info);
        if (required <= 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(required);
        try
        {
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetail(
                    set, ref interfaceData, buffer, required, out _, ref info))
            {
                return null;
            }

            return Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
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

    private static bool TryGetGuid(
        IntPtr set, ref SP_DEVINFO_DATA info, DEVPROPKEY key, out Guid value)
    {
        value = Guid.Empty;
        var buffer = new byte[16];
        if (!SetupDiGetDeviceProperty(
                set, ref info, ref key, out var type, buffer, buffer.Length,
                out var required, 0) ||
            type != DevPropTypeGuid ||
            required < 16)
        {
            return false;
        }

        value = new Guid(buffer.AsSpan(0, 16));
        return true;
    }

    private sealed class Candidate(ushort vid, ushort pid)
    {
        public ushort Vid { get; } = vid;
        public ushort Pid { get; } = pid;
        public bool HasMouseCollection { get; set; }
        public bool HasKeyboardCollection { get; set; }
        public string Manufacturer { get; set; } = string.Empty;
        public string Product { get; set; } = string.Empty;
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

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(
        ref Guid classGuid, string? enumerator, IntPtr hwndParent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref SP_DEVICE_INTERFACE_DATA deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize,
        out int requiredSize, ref SP_DEVINFO_DATA deviceInfoData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInstanceId(
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        StringBuilder deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceProperty(
        IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData,
        ref DEVPROPKEY propertyKey, out uint propertyType, byte[] propertyBuffer,
        int propertyBufferSize, out int requiredSize, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetProductString(
        IntPtr device, StringBuilder buffer, int bufferLength);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetManufacturerString(
        IntPtr device, StringBuilder buffer, int bufferLength);
}
