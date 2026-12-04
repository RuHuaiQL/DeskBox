using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeskBox.Services.Battery;

/// <summary>Xbox 无线手柄（XInput 只提供档位，映射为 5/20/60/100%）。</summary>
public sealed class XInputBatteryProvider : IPeripheralBatteryProvider
{
    private const byte BatteryDevTypeGamepad = 0;

    public string Name => "XInput";

    public Task<IReadOnlyList<PeripheralBattery>> ReadAsync(
        CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<PeripheralBattery>>(() =>
        {
            var found = new List<PeripheralBattery>();
            for (uint index = 0; index < 4 && !cancellationToken.IsCancellationRequested; index++)
            {
                try
                {
                    if (XInputGetBatteryInformation(
                            index, BatteryDevTypeGamepad, out var info) != 0)
                    {
                        continue;
                    }

                    // 0=未连接；1=有线（没有电池，但仍显示为已连接手柄）。
                    if (info.BatteryType == 0)
                    {
                        continue;
                    }

                    var wired = info.BatteryType == 1;
                    var percent = wired
                        ? 0
                        : info.BatteryLevel switch
                        {
                            0 => 5,
                            1 => 20,
                            2 => 60,
                            _ => 100,
                        };

                    found.Add(new PeripheralBattery(
                        $"xinput:{index}",
                        $"Xbox 手柄 {index + 1}",
                        PeripheralDeviceKind.Gamepad,
                        percent,
                        false,
                        PeripheralConnection.Xbox,
                        BatterySource.XInput,
                        DateTimeOffset.Now,
                        IsWired: wired,
                        HasBattery: !wired));
                }
                catch (DllNotFoundException)
                {
                    return found;
                }
                catch (EntryPointNotFoundException)
                {
                    return found;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Battery/XInput] 槽位 {index}: {ex.Message}");
                }
            }

            return found;
        }, cancellationToken);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct XINPUT_BATTERY_INFORMATION
    {
        public byte BatteryType;
        public byte BatteryLevel;
    }

    [DllImport("xinput1_4.dll")]
    private static extern uint XInputGetBatteryInformation(
        uint dwUserIndex, byte devType,
        out XINPUT_BATTERY_INFORMATION batteryInformation);
}
