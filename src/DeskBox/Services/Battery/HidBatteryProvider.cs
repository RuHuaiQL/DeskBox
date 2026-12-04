using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace DeskBox.Services.Battery;

/// <summary>
/// 标准 HID Battery 控件（Generic Device Controls 0x06/0x20，
/// 以及部分设备使用的 Battery System 0x85 页面）。
/// 通过 HidP/HidD 读取 feature/input report；打不开或没有电池字段就跳过。
/// </summary>
public sealed class HidBatteryProvider : IPeripheralBatteryProvider
{
    private static readonly Guid HidInterfaceGuid =
        new("4d1e55b2-f16f-11cf-88cb-001111000030");

    private const uint DigcfPresent = 0x00000002;
    private const uint DigcfDeviceInterface = 0x00000010;
    private const uint GenericRead = 0x80000000;
    private const uint FileShareRead = 0x00000001;
    private const uint FileShareWrite = 0x00000002;
    private const uint OpenExisting = 3;
    private const int HidpStatusSuccess = 0x00110000;

    private const int HidpInput = 0;
    private const int HidpFeature = 2;

    public string Name => "HID";

    public Task<IReadOnlyList<PeripheralBattery>> ReadAsync(
        CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<PeripheralBattery>>(() =>
        {
            var found = new List<PeripheralBattery>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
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
                        var path = GetInterfacePath(set, ref interfaceData);
                        if (string.IsNullOrWhiteSpace(path))
                        {
                            continue;
                        }

                        var item = ReadDevice(path);
                        if (item is not null && seen.Add(item.Id))
                        {
                            found.Add(item);
                        }
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[Battery/HID] 跳过接口: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Battery/HID] 枚举失败: {ex.Message}");
            }
            finally
            {
                if (set != IntPtr.Zero && set != new IntPtr(-1))
                {
                    SetupDiDestroyDeviceInfoList(set);
                }
            }

            return found;
        }, cancellationToken);
    }

    private static PeripheralBattery? ReadDevice(string path)
    {
        var handle = CreateFile(
            path, GenericRead, FileShareRead | FileShareWrite,
            IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
        {
            return null;
        }

        IntPtr preparsed = IntPtr.Zero;
        try
        {
            if (!HidD_GetPreparsedData(handle, out preparsed) || preparsed == IntPtr.Zero)
            {
                return null;
            }

            if (HidP_GetCaps(preparsed, out var caps) != HidpStatusSuccess)
            {
                return null;
            }

            var attributes = new HIDD_ATTRIBUTES
            {
                Size = Marshal.SizeOf<HIDD_ATTRIBUTES>(),
            };
            HidD_GetAttributes(handle, ref attributes);

            var percent = TryReadBattery(handle, preparsed, caps, HidpFeature, caps.FeatureReportByteLength, caps.NumberFeatureValueCaps);
            if (percent is null)
            {
                percent = TryReadBattery(handle, preparsed, caps, HidpInput, caps.InputReportByteLength, caps.NumberInputValueCaps);
            }

            if (percent is null)
            {
                return null;
            }

            var product = new StringBuilder(256);
            HidD_GetProductString(handle, product, product.Capacity * 2);
            var name = product.Length > 0
                ? product.ToString().Trim()
                : "HID 外设";

            var mac = BatteryDeviceClassifier.ExtractMac(path);
            var connection = path.Contains("BTHLE", StringComparison.OrdinalIgnoreCase) ||
                             path.Contains("BTHENUM", StringComparison.OrdinalIgnoreCase)
                ? PeripheralConnection.BluetoothLe
                : PeripheralConnection.UsbReceiver;
            var id = mac is not null
                ? $"bt:{mac}"
                : attributes.VendorID != 0 && attributes.ProductID != 0
                    ? $"usb:{attributes.VendorID:x4}:{attributes.ProductID:x4}"
                    : $"hid:{BatteryDeviceClassifier.NormalizeName(name)}";

            return new PeripheralBattery(
                id,
                name,
                BatteryDeviceClassifier.Classify(name, connection: connection),
                percent.Value,
                false,
                connection,
                BatterySource.Hid,
                DateTimeOffset.Now);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[Battery/HID] 读取失败: {ex.Message}");
            return null;
        }
        finally
        {
            if (preparsed != IntPtr.Zero)
            {
                HidD_FreePreparsedData(preparsed);
            }

            CloseHandle(handle);
        }
    }

    private static int? TryReadBattery(
        IntPtr handle,
        IntPtr preparsed,
        HIDP_CAPS caps,
        int reportType,
        int reportLength,
        int valueCapCount)
    {
        if (reportLength <= 0 || valueCapCount <= 0)
        {
            return null;
        }

        // 用原始字节缓冲接收 HIDP_VALUE_CAPS，避免托管结构布局与系统版本不一致
        // 导致的数组封送越界。Windows SDK 中 sizeof(HIDP_VALUE_CAPS) 恒为 72 字节。
        const int valueCapSize = 72;
        var capacity = Math.Min(valueCapCount, 64);
        var length = (ushort)capacity;
        var raw = new byte[Math.Max(128, capacity * valueCapSize)];
        if (HidP_GetValueCaps(
                reportType, raw, ref length, preparsed) != HidpStatusSuccess)
        {
            return null;
        }

        for (var i = 0; i < length; i++)
        {
            var offset = i * valueCapSize;
            if (offset + valueCapSize > raw.Length)
            {
                break;
            }

            var usagePage = BitConverter.ToUInt16(raw, offset);
            var reportId = raw[offset + 2];
            var isRange = raw[offset + 12] != 0;
            var linkCollection = BitConverter.ToUInt16(raw, offset + 6);
            var logicalMax = BitConverter.ToInt32(raw, offset + 44);
            var usageMin = BitConverter.ToUInt16(raw, offset + 56);
            var usage = isRange ? usageMin : BitConverter.ToUInt16(raw, offset + 56);
            var usageMax = BitConverter.ToUInt16(raw, offset + 58);

            if (!IsBatteryUsage(usagePage, isRange, usage, usageMax))
            {
                continue;
            }

            var buffer = new byte[reportLength];
            buffer[0] = reportId;

            var read = reportType == HidpFeature
                ? HidD_GetFeature(handle, buffer, buffer.Length)
                : HidD_GetInputReport(handle, buffer, buffer.Length);
            if (!read)
            {
                continue;
            }

            var status = HidP_GetUsageValue(
                reportType, usagePage, linkCollection, usage,
                out var value, preparsed, buffer, buffer.Length);
            if (status != HidpStatusSuccess)
            {
                continue;
            }

            if (value <= 100)
            {
                return (int)value;
            }

            if (logicalMax > 0)
            {
                var scaled = (int)Math.Round(value * 100.0 / logicalMax);
                if (scaled is >= 0 and <= 100)
                {
                    return scaled;
                }
            }
        }

        return null;
    }

    private static bool IsBatteryUsage(
        ushort usagePage, bool isRange, ushort usage, ushort usageMax)
    {
        if (usagePage == 0x06 && (usage == 0x20 || (isRange && usage <= 0x20 && usageMax >= 0x20)))
        {
            return true;
        }

        if (usagePage != 0x85)
        {
            return false;
        }

        // Battery System (0x85): 0x64 RelativeStateOfCharge, 0x65 AbsoluteStateOfCharge,
        // 0x66 RemainingCapacity，兼容部分固件使用的 0x06 / 0x20 / 0x2A。
        if (!isRange)
        {
            return usage is 0x64 or 0x65 or 0x66 or 0x06 or 0x20 or 0x2A;
        }

        return (usage <= 0x66 && usageMax >= 0x64) ||
               (usage <= 0x2A && usageMax >= 0x06);
    }

    private static string? GetInterfacePath(
        IntPtr set, ref SP_DEVICE_INTERFACE_DATA interfaceData)
    {
        SetupDiGetDeviceInterfaceDetail(
            set, ref interfaceData, IntPtr.Zero, 0, out var required, IntPtr.Zero);
        if (required <= 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(required);
        try
        {
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetail(
                    set, ref interfaceData, buffer, required, out _, IntPtr.Zero))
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

    [StructLayout(LayoutKind.Sequential)]
    private struct SP_DEVICE_INTERFACE_DATA
    {
        public int cbSize;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HIDD_ATTRIBUTES
    {
        public int Size;
        public ushort VendorID;
        public ushort ProductID;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Explicit, Size = 64)]
    private struct HIDP_CAPS
    {
        [FieldOffset(0)] public ushort Usage;
        [FieldOffset(2)] public ushort UsagePage;
        [FieldOffset(4)] public ushort InputReportByteLength;
        [FieldOffset(6)] public ushort OutputReportByteLength;
        [FieldOffset(8)] public ushort FeatureReportByteLength;
        [FieldOffset(44)] public ushort NumberLinkCollectionNodes;
        [FieldOffset(46)] public ushort NumberInputButtonCaps;
        [FieldOffset(48)] public ushort NumberInputValueCaps;
        [FieldOffset(50)] public ushort NumberInputDataIndices;
        [FieldOffset(52)] public ushort NumberOutputButtonCaps;
        [FieldOffset(54)] public ushort NumberOutputValueCaps;
        [FieldOffset(56)] public ushort NumberOutputDataIndices;
        [FieldOffset(58)] public ushort NumberFeatureButtonCaps;
        [FieldOffset(60)] public ushort NumberFeatureValueCaps;
        [FieldOffset(62)] public ushort NumberFeatureDataIndices;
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
        out int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetAttributes(
        IntPtr device, ref HIDD_ATTRIBUTES attributes);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetPreparsedData(IntPtr device, out IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll", CharSet = CharSet.Unicode)]
    private static extern bool HidD_GetProductString(
        IntPtr device, StringBuilder buffer, int bufferLength);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetFeature(
        IntPtr device, byte[] reportBuffer, int reportBufferLength);

    [DllImport("hid.dll")]
    private static extern bool HidD_GetInputReport(
        IntPtr device, byte[] reportBuffer, int reportBufferLength);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HIDP_CAPS capabilities);

    [DllImport("hid.dll")]
    private static extern int HidP_GetValueCaps(
        int reportType, [Out] byte[] valueCaps,
        ref ushort valueCapsLength, IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetUsageValue(
        int reportType, ushort usagePage, ushort linkCollection, ushort usage,
        out uint usageValue, IntPtr preparsedData, byte[] report, int reportLength);
}
