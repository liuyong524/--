using System.Collections.Concurrent;
using MES.Platform.Devices;
using MES.Platform.Line;

namespace MES.Server;

/// <summary>
/// 工站设备注册中心：按工站号为每个已启动工站维护独立的 <see cref="SimulatedPlcDevice"/>（独立队列），
/// 供后台循环（MesHostedService）与外部 API 触发共享访问，避免多工站共用单一 PLC 队列。
/// 同时维护每个工站的运行时统计 <see cref="StationRuntimeStat"/>，供 Monitor 页面实时展示。
/// 进程级单例，线程安全。
/// </summary>
public class StationDeviceHost
{
    private readonly ConcurrentDictionary<string, SimulatedPlcDevice> _devices = new();
    private readonly ConcurrentDictionary<string, StationRuntimeStat> _stats = new();

    public SimulatedPlcDevice GetOrAdd(string stationNo)
        => _devices.GetOrAdd(stationNo, _ => new SimulatedPlcDevice());

    public SimulatedPlcDevice? Get(string stationNo)
        => _devices.TryGetValue(stationNo, out var dev) ? dev : null;

    public ICollection<SimulatedPlcDevice> GetAll()
        => _devices.Values;

    /// <summary>取得指定工站的运行时统计（不存在时创建）。</summary>
    public StationRuntimeStat Stat(string stationNo)
        => _stats.GetOrAdd(stationNo, _ => new StationRuntimeStat());
}