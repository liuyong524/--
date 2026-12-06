namespace MES.Platform.Abstractions;

/// <summary>
/// 装配参数：独立装配步骤的入参，由 REST /api/stations/{stationNo}/assemble 单独触发（入队异步，同 Load/Unload）。
/// 运行于 Load 之后、Unload 之前：UnitSN 为 Load 上料的主条码，ComponentSN 为本步扫描的零件码列表。
/// </summary>
public class AssembleParam
{
    public string UnitSN { get; set; } = "";
    public List<string> ComponentSN { get; set; } = new();
}