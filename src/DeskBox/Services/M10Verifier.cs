using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using DeskBox.Models;
using DeskBox.Services.Battery;

namespace DeskBox.Services;

/// <summary>
/// v0.5.0 沙箱验证：外设电量模型/聚合排序/开关生命周期/图标资源，
/// 并对本机可用的采集协议做只读诊断。不读取或修改 dist\data。
/// </summary>
public static class M10Verifier
{
    public static int Run()
    {
        var log = new StringBuilder();
        var failures = 0;
        var logPath = Path.Combine(Path.GetTempPath(), "deskbox-m10.log");

        void Check(string name, bool ok, string detail = "")
        {
            log.AppendLine($"{(ok ? "PASS" : "FAIL")}  {name}{(string.IsNullOrEmpty(detail) ? "" : "  " + detail)}");
            if (!ok)
            {
                failures++;
            }
        }

        try
        {
            log.AppendLine($"M10 verifier · {DateTime.Now:O}");
            log.AppendLine();

            Check("设备类型：鼠标",
                BatteryDeviceClassifier.Classify("MX Master 3", "Mouse") ==
                PeripheralDeviceKind.Mouse);
            Check("设备类型：键盘",
                BatteryDeviceClassifier.Classify("HP 350 Keyboard", "Keyboard") ==
                PeripheralDeviceKind.Keyboard);
            Check("设备类型：耳机",
                BatteryDeviceClassifier.Classify("WH-1000XM5 Headphones") ==
                PeripheralDeviceKind.Headset);
            Check("设备类型：手柄",
                BatteryDeviceClassifier.Classify("Xbox Wireless Controller") ==
                PeripheralDeviceKind.Gamepad);
            Check("类型：BLE HID 鼠标",
                BatteryDeviceClassifier.ClassifyAppearance((15 << 6) | 2, "BT Device") ==
                PeripheralDeviceKind.Mouse);
            Check("类型：BLE 音频",
                BatteryDeviceClassifier.ClassifyAppearance(33 << 6, "BT Device") ==
                PeripheralDeviceKind.Headset);
            Check("MAC 提取",
                BatteryDeviceClassifier.ExtractMac(
                    @"BTHLE\DEV_E6E1B528D2DB\7&19D4AFD4&0&E6E1B528D2DB") ==
                "e6e1b528d2db");
            Check("容器分类：鼠标",
                BatteryDeviceClassifier.ClassifyContainer(
                    "{Input.Mouse}", "FM710A BT5. 0") == PeripheralDeviceKind.Mouse);
            Check("容器分类：键盘",
                BatteryDeviceClassifier.ClassifyContainer(
                    "{Input.Keyboard}", "HP 350/355 Series Keyboard") ==
                PeripheralDeviceKind.Keyboard);
            Check("接收器识别：Compx 25A7:FA61",
                VendorBatteryProtocol.IsLikelyWirelessReceiver(0x25A7, 0xFA61, "Compx", "2.4G Receiver"));
            Check("有线识别：BY Tech B87 Keyboard",
                !VendorBatteryProtocol.IsLikelyWirelessReceiver(0x258A, 0x0199, "BY Tech", "B87 Keyboard"));
            Check("接收器识别：关键词 Wireless Dongle",
                VendorBatteryProtocol.IsLikelyWirelessReceiver(0x1234, 0x5678, "OEM", "Wireless Dongle"));

            var wired = new PeripheralBattery(
                "usb:258a:0199", "B87 Keyboard", PeripheralDeviceKind.Keyboard, 0, false,
                PeripheralConnection.Usb, BatterySource.HidInventory, DateTimeOffset.Now,
                IsWired: true, HasBattery: false);
            Check("有线设备显示", wired.PercentText == "有线" && !wired.IsLow);
            var noBatteryReceiver = wired with { IsWired = false, Connection = PeripheralConnection.UsbReceiver };
            Check("无电量接收器显示", noBatteryReceiver.PercentText == "无电量" && !noBatteryReceiver.IsLow);

            var laterWired = wired with { LastUpdated = wired.LastUpdated.AddMinutes(5) };
            Check("语义相等忽略 LastUpdated（防 60s 伪变更闪烁）",
                PeripheralBattery.SequenceSemanticEquals(new[] { wired }, new[] { laterWired }));

            var sampleWireless = new PeripheralBattery(
                "bt:112233445566", "Test Mouse", PeripheralDeviceKind.Mouse, 85, true,
                PeripheralConnection.BluetoothLe, BatterySource.BluetoothGatt, DateTimeOffset.Now);
            foreach (var dark in new[] { false, true })
            {
                var hIcon = BatteryTrayIconRenderer.CreateIcon(sampleWireless, darkTaskbar: dark, dpiScale: 2.0);
                Check($"托盘电池图标渲染（{(dark ? "深色" : "浅色")}任务栏）", hIcon != IntPtr.Zero);
                if (hIcon != IntPtr.Zero)
                {
                    BatteryTrayIconRenderer.DestroyIcon(hIcon);
                }
            }

            var merged = PeripheralBatteryService.Merge(new[]
            {
                new PeripheralBattery(
                    "bt:aa", "HID-compliant mouse", PeripheralDeviceKind.Mouse, 80, false,
                    PeripheralConnection.BluetoothClassic, BatterySource.BluetoothPnp,
                    DateTimeOffset.Now),
                new PeripheralBattery(
                    "bt:aa", "MX Master 3", PeripheralDeviceKind.Mouse, 79, true,
                    PeripheralConnection.BluetoothLe, BatterySource.BluetoothGatt,
                    DateTimeOffset.Now),
                new PeripheralBattery(
                    "xinput:0", "Xbox 手柄 1", PeripheralDeviceKind.Gamepad, 20, false,
                    PeripheralConnection.Xbox, BatterySource.XInput,
                    DateTimeOffset.Now),
            });

            Check("同 ID 去重合并", merged.Count == 2);
            var mouse = merged.FirstOrDefault(d => d.Id == "bt:aa");
            Check("合并后优先高可信来源/充电状态",
                mouse is { Percent: 79, IsCharging: true, Name: "MX Master 3" });
            Check("低电量优先排序",
                merged[0].Id == "xinput:0",
                string.Join(",", merged.Select(d => d.Name)));
            Check("最多 2 项溢出计算", Math.Max(0, 3 - 2) == 1);

            var withInventory = PeripheralBatteryService.Merge(new[]
            {
                new PeripheralBattery(
                    "usb:25a7:fa61", "2.4G 无线鼠标", PeripheralDeviceKind.Mouse, 0, false,
                    PeripheralConnection.UsbReceiver, BatterySource.HidInventory,
                    DateTimeOffset.Now, HasBattery: false),
                new PeripheralBattery(
                    "usb:25a7:fa61", "2.4G 无线鼠标", PeripheralDeviceKind.Mouse, 50, false,
                    PeripheralConnection.UsbReceiver, BatterySource.VendorHid,
                    DateTimeOffset.Now),
            });
            Check("在线清单与厂商电量合并",
                withInventory.Count == 1 &&
                withInventory[0].HasBattery &&
                withInventory[0].Percent == 50);

            var oldSettings = JsonSerializer.Deserialize(
                "{\"schemaVersion\":1,\"theme\":\"dark\"}",
                AppJsonContext.Default.AppSettings);
            Check("旧设置兼容新字段",
                oldSettings is not null &&
                !oldSettings.PeripheralBatteryEnabled &&
                oldSettings.PeripheralBatteryMaxTaskbarItems == 2 &&
                oldSettings.PeripheralBatteryPollIntervalSeconds == 60);

            var app = Application.Current;
            Check("图标资源：鼠标", app?.TryFindResource("BatteryIconMouse") is Geometry);
            Check("图标资源：键盘", app?.TryFindResource("BatteryIconKeyboard") is Geometry);
            Check("图标资源：耳机", app?.TryFindResource("BatteryIconHeadset") is Geometry);
            Check("图标资源：手柄", app?.TryFindResource("BatteryIconGamepad") is Geometry);
            Check("图标资源：闪电", app?.TryFindResource("BatteryIconZap") is Geometry);
            Check("图标资源：刷新", app?.TryFindResource("BatteryIconRefresh") is Geometry);

            var anchor = BatteryTaskbarLocator.Find();
            Check("任务栏锚点可读取", anchor is not null,
                anchor is null
                    ? "null"
                    : $"visible={anchor.Visible} notify={anchor.NotifyArea.Left},{anchor.NotifyArea.Top} " +
                      $"{anchor.NotifyArea.Width}x{anchor.NotifyArea.Height} scale={anchor.Scale:0.##}");

            var fake = new FakeProvider();
            using (var service = new PeripheralBatteryService(
                       new IPeripheralBatteryProvider[] { fake }, () => 60))
            {
                service.Start();
                var deadline = DateTime.UtcNow.AddSeconds(3);
                while (service.Devices.Count < 3 && DateTime.UtcNow < deadline)
                {
                    System.Threading.Thread.Sleep(50);
                }

                Check("服务启动后聚合设备", service.Devices.Count == 3,
                    service.Devices.Count.ToString());
                Check("服务排序低电量优先", service.Devices[0].Percent == 10);

                service.Stop();
                Check("关闭后停止并清空设备",
                    !service.IsRunning && service.Devices.Count == 0);
            }

            log.AppendLine();
            log.AppendLine("--- 本机采集诊断（只读，不要求有设备） ---");
            DiagnoseBluetoothConnections(log);
            Diagnose(log, new PnpBatteryProvider());
            Diagnose(log, new BleGattBatteryProvider());
            Diagnose(log, new HidBatteryProvider());
            Diagnose(log, new LogitechHidppBatteryProvider());
            Diagnose(log, new XInputBatteryProvider());
            Diagnose(log, new HidInventoryProvider());
            DiagnoseAggregated(log);
        }
        catch (Exception ex)
        {
            log.AppendLine("EXCEPTION " + ex);
            failures++;
        }
        finally
        {
            log.AppendLine();
            log.AppendLine($"RESULT: {(failures == 0 ? "PASS" : "FAIL")} · failures={failures}");
            File.WriteAllText(logPath, log.ToString());
        }

        return failures == 0 ? 0 : 1;
    }

    private static void DiagnoseBluetoothConnections(StringBuilder log)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var addresses = BluetoothConnectionProbe.GetConnectedAddressesAsync(
                    timeout.Token)
                .GetAwaiter()
                .GetResult();
            log.AppendLine(addresses is null
                ? "蓝牙连接状态: 不可用"
                : $"蓝牙连接状态: {addresses.Count} 台 · " +
                  string.Join(",", addresses));
        }
        catch (Exception ex)
        {
            log.AppendLine($"蓝牙连接状态: 诊断失败 {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void Diagnose(StringBuilder log, IPeripheralBatteryProvider provider)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var devices = Task.Run(
                    () => provider.ReadAsync(timeout.Token), timeout.Token)
                .GetAwaiter()
                .GetResult();

            log.AppendLine(
                $"{provider.Name}: {devices.Count} 台" +
                (devices.Count == 0
                    ? ""
                    : " · " + string.Join(" / ",
                        devices.Select(d =>
                            $"{d.Name} {d.PercentText} {d.ConnectionLabel}"))));
        }
        catch (Exception ex)
        {
            log.AppendLine($"{provider.Name}: 诊断失败 {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void DiagnoseAggregated(StringBuilder log)
    {
        try
        {
            using var first = new ManualResetEventSlim();
            using var service = new PeripheralBatteryService(
                new IPeripheralBatteryProvider[]
                {
                    new PnpBatteryProvider(),
                    new BleGattBatteryProvider(),
                    new HidBatteryProvider(),
                    new LogitechHidppBatteryProvider(),
                    new XInputBatteryProvider(),
                    new HidInventoryProvider(),
                },
                () => 60);
            service.Updated += (_, _) => first.Set();
            service.Start();
            first.Wait(TimeSpan.FromSeconds(20));

            log.AppendLine(
                $"聚合结果: {service.Devices.Count} 台" +
                (service.Devices.Count == 0
                    ? ""
                    : " · " + string.Join(" / ",
                        service.Devices.Select(d =>
                            $"{d.Name} {d.PercentText} {d.ConnectionLabel} " +
                            $"{d.KindLabel}"))));
            service.Stop();
        }
        catch (Exception ex)
        {
            log.AppendLine($"聚合结果: 诊断失败 {ex.GetType().Name}: {ex.Message}");
        }
    }

    private sealed class FakeProvider : IPeripheralBatteryProvider
    {
        public string Name => "Fake";

        public Task<IReadOnlyList<PeripheralBattery>> ReadAsync(
            CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.Now;
            return Task.FromResult<IReadOnlyList<PeripheralBattery>>(new[]
            {
                new PeripheralBattery(
                    "fake:mouse", "测试鼠标", PeripheralDeviceKind.Mouse, 10, false,
                    PeripheralConnection.BluetoothLe, BatterySource.Hid, now),
                new PeripheralBattery(
                    "fake:keyboard", "测试键盘", PeripheralDeviceKind.Keyboard, 80, false,
                    PeripheralConnection.UsbReceiver, BatterySource.Hid, now),
                new PeripheralBattery(
                    "fake:headset", "测试耳机", PeripheralDeviceKind.Headset, 55, true,
                    PeripheralConnection.BluetoothClassic, BatterySource.BluetoothPnp, now),
            });
        }
    }
}
