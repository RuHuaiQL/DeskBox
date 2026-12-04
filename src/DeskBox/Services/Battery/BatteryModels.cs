using System.Globalization;
using System.Text.RegularExpressions;

namespace DeskBox.Services.Battery;

public enum PeripheralDeviceKind
{
    Mouse,
    Keyboard,
    Headset,
    Gamepad,
    Generic,
}

public enum PeripheralConnection
{
    BluetoothClassic,
    BluetoothLe,
    UsbReceiver,
    Usb,
    Xbox,
    Unknown,
}

public enum BatterySource
{
    BluetoothPnp,
    BluetoothGatt,
    XInput,
    Hid,
    LogitechHidpp,
    VendorHid,
    HidInventory,
}

/// <summary>一台已连接的外设及其电量/供电状态。</summary>
public sealed record PeripheralBattery(
    string Id,
    string Name,
    PeripheralDeviceKind Kind,
    int Percent,
    bool IsCharging,
    PeripheralConnection Connection,
    BatterySource Source,
    DateTimeOffset LastUpdated,
    bool IsWired = false,
    bool HasBattery = true)
{
    public bool IsLow => HasBattery && Percent <= 20;

    public string PercentText => HasBattery
        ? Percent.ToString(CultureInfo.InvariantCulture) + "%"
        : IsWired
            ? "有线"
            : "无电量";

    public bool SemanticEquals(PeripheralBattery other)
        => string.Equals(Id, other.Id, StringComparison.OrdinalIgnoreCase) &&
           string.Equals(Name, other.Name, StringComparison.Ordinal) &&
           Kind == other.Kind &&
           Percent == other.Percent &&
           IsCharging == other.IsCharging &&
           Connection == other.Connection &&
           Source == other.Source &&
           IsWired == other.IsWired &&
           HasBattery == other.HasBattery;

    public static bool SequenceSemanticEquals(
        IReadOnlyList<PeripheralBattery> a,
        IReadOnlyList<PeripheralBattery> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        for (var i = 0; i < a.Count; i++)
        {
            if (!a[i].SemanticEquals(b[i]))
            {
                return false;
            }
        }

        return true;
    }

    public string ConnectionLabel => Connection switch
    {
        PeripheralConnection.BluetoothLe => "BLE",
        PeripheralConnection.BluetoothClassic => "蓝牙",
        PeripheralConnection.UsbReceiver => "2.4G",
        PeripheralConnection.Xbox => "手柄",
        PeripheralConnection.Usb => "USB",
        _ => "外设",
    };

    public string KindLabel => Kind switch
    {
        PeripheralDeviceKind.Mouse => "鼠标",
        PeripheralDeviceKind.Keyboard => "键盘",
        PeripheralDeviceKind.Headset => "耳机",
        PeripheralDeviceKind.Gamepad => "手柄",
        _ => "外设",
    };

    internal int SourcePriority => Source switch
    {
        BatterySource.BluetoothGatt => 50,
        BatterySource.BluetoothPnp => 40,
        BatterySource.LogitechHidpp => 30,
        BatterySource.VendorHid => 25,
        BatterySource.Hid => 20,
        BatterySource.XInput => 15,
        BatterySource.HidInventory => 5,
        _ => 10,
    };
}

public static class BatteryDeviceClassifier
{
    private static readonly Regex MacPattern = new(
        "(?<![0-9A-Fa-f])([0-9A-Fa-f]{12})(?![0-9A-Fa-f])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static PeripheralDeviceKind Classify(
        string? name,
        string? className = null,
        PeripheralConnection connection = PeripheralConnection.Unknown)
    {
        var text = $"{name} {className}".ToLowerInvariant();

        if (ContainsAny(text,
                "手柄", "gamepad", "game pad", "controller", "joystick",
                "dualsense", "dualshock", "xbox", "switch pro", "pro controller"))
        {
            return PeripheralDeviceKind.Gamepad;
        }

        if (ContainsAny(text,
                "耳机", "耳麦", "头戴", "headset", "headphone", "earbud", "earbuds",
                "buds", "speaker", "音箱", "audio", "airpods"))
        {
            return PeripheralDeviceKind.Headset;
        }

        if (ContainsAny(text, "鼠标", "mouse", "trackball", "trackpad", "轨迹球"))
        {
            return PeripheralDeviceKind.Mouse;
        }

        if (ContainsAny(text, "键盘", "keyboard", "keypad"))
        {
            return PeripheralDeviceKind.Keyboard;
        }

        return connection switch
        {
            PeripheralConnection.Xbox => PeripheralDeviceKind.Gamepad,
            _ => PeripheralDeviceKind.Generic,
        };
    }

    /// <summary>
    /// 优先使用 Windows 设备容器的分类（例如 {Input.Mouse} / {Input.Keyboard}）。
    /// 这比设备名称可靠：很多接收器和 OEM 鼠标的名称只有型号，不能说明类型。
    /// </summary>
    public static PeripheralDeviceKind ClassifyContainer(
        string? containerCategory,
        string? name,
        string? className = null,
        PeripheralConnection connection = PeripheralConnection.Unknown)
    {
        if (!string.IsNullOrWhiteSpace(containerCategory))
        {
            var category = containerCategory.ToLowerInvariant();
            if (category.Contains("mouse", StringComparison.Ordinal) ||
                category.Contains("trackball", StringComparison.Ordinal) ||
                category.Contains("trackpad", StringComparison.Ordinal))
            {
                return PeripheralDeviceKind.Mouse;
            }

            if (category.Contains("keyboard", StringComparison.Ordinal) ||
                category.Contains("keypad", StringComparison.Ordinal))
            {
                return PeripheralDeviceKind.Keyboard;
            }

            if (category.Contains("gamepad", StringComparison.Ordinal) ||
                category.Contains("controller", StringComparison.Ordinal) ||
                category.Contains("joystick", StringComparison.Ordinal))
            {
                return PeripheralDeviceKind.Gamepad;
            }

            if (category.Contains("audio", StringComparison.Ordinal) ||
                category.Contains("headphone", StringComparison.Ordinal) ||
                category.Contains("headset", StringComparison.Ordinal))
            {
                return PeripheralDeviceKind.Headset;
            }
        }

        return Classify(name, className, connection);
    }

    /// <summary>Bluetooth LE Appearance：category 在高 10 位，subcategory 在低 6 位。</summary>
    public static PeripheralDeviceKind ClassifyAppearance(ushort appearance, string? name)
    {
        var category = appearance >> 6;
        var subCategory = appearance & 0x3F;

        if (category == 15) // Human Interface Device
        {
            return subCategory switch
            {
                1 => PeripheralDeviceKind.Keyboard,
                2 => PeripheralDeviceKind.Mouse,
                3 or 4 => PeripheralDeviceKind.Gamepad,
                _ => Classify(name, connection: PeripheralConnection.BluetoothLe),
            };
        }

        if (category is 33 or 34) // Audio Sink / Source
        {
            return PeripheralDeviceKind.Headset;
        }

        if (category == 39) // Gaming
        {
            return PeripheralDeviceKind.Gamepad;
        }

        return Classify(name, connection: PeripheralConnection.BluetoothLe);
    }

    public static string? ExtractMac(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var match = MacPattern.Match(text);
        return match.Success ? match.Groups[1].Value.ToLowerInvariant() : null;
    }

    public static string FormatMac(ulong address)
        => address.ToString("X12", CultureInfo.InvariantCulture).ToLowerInvariant();

    public static string NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        var chars = name
            .Where(c => char.IsLetterOrDigit(c))
            .Select(char.ToLowerInvariant)
            .ToArray();
        return new string(chars);
    }

    private static bool ContainsAny(string text, params string[] values)
        => values.Any(v => text.Contains(v, StringComparison.OrdinalIgnoreCase));
}
