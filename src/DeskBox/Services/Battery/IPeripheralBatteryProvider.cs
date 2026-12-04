namespace DeskBox.Services.Battery;

/// <summary>单个电量采集协议。实现必须自行捕获设备访问异常，不得阻塞 UI 线程。</summary>
public interface IPeripheralBatteryProvider
{
    string Name { get; }

    Task<IReadOnlyList<PeripheralBattery>> ReadAsync(CancellationToken cancellationToken);
}
