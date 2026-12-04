namespace DeskBox.Services.Battery;

/// <summary>
/// 2.4G 接收器识别与已验证的厂商电量协议。
/// 注：经实机多次采样核验，Compx/Areson 25A7:FA61 的 feature report 6
/// 恒定返回 06-00-02-64-64-64-92-32，属于固件静态配置而非实时电量，
/// 且该接收器无 vendor output 电量查询端点，因此不再将其误解析为 50%。
/// </summary>
internal static class VendorBatteryProtocol
{
    private static readonly HashSet<string> KnownReceiverVidPids = new(StringComparer.OrdinalIgnoreCase)
    {
        "25a7:fa61", // Compx/Areson 2.4G Receiver (HP FM710A 等)
        "25a7:fa67",
        "25a7:fa70",
        "046d:c52b", // Logitech Unifying
        "046d:c548", // Logitech Bolt
        "046d:c539", // Logitech Lightspeed
        "046d:c547", // Logitech Lightspeed
        "1532:0084", // Razer HyperSpeed
        "1038:1836", // SteelSeries Wireless Receiver
        "1b1c:1b7b", // Corsair Slipstream
    };

    private static readonly string[] ReceiverKeywords =
    {
        "receiver",
        "dongle",
        "2.4g",
        "wireless",
        "nano",
        "unifying",
        "bolt",
        "lightspeed",
        "slipstream",
        "hyperspeed",
        "接收器",
        "无线",
    };

    /// <summary>
    /// 判断一台 USB HID 设备更可能是 2.4G 无线接收器，还是普通有线 USB 外设。
    /// </summary>
    public static bool IsLikelyWirelessReceiver(
        ushort vid, ushort pid, string? manufacturer, string? product)
    {
        var key = $"{vid:x4}:{pid:x4}";
        if (KnownReceiverVidPids.Contains(key))
        {
            return true;
        }

        // Logitech 接收器常见 PID 段（0xC500..0xC5FF）
        if (vid == 0x046D && (pid & 0xFF00) == 0xC500)
        {
            return true;
        }

        var combined = $"{manufacturer} {product}";
        if (string.IsNullOrWhiteSpace(combined))
        {
            return false;
        }

        foreach (var keyword in ReceiverKeywords)
        {
            if (combined.Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
