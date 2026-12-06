namespace MES.Platform.Stations;

/// <summary>
/// 工厂报工服务：三阶段(Load/Assemble/Unload)对接工厂 MES 的 HTTP 报工入口。
/// 对齐原 ACC ACCToMESByDB_XML(_report) 的 ReportLoadData/ReportUnitIDData/ReportUnloadData/ReportNGWIPData。
/// 二期对接真实工厂 MES 时替换为 HTTP XML 实现，脚本侧调用签名保持不变。
/// </summary>
public interface IReportService
{
    /// <summary>进站报工（原 ACC _report.ReportLoadData）。</summary>
    Task<bool> ReportLoadData(string unitSn, StnRunningData data, Dictionary<string, object?> hash, ref string message);

    /// <summary>离散装配/条码绑定报工（原 ACC _report.ReportUnitIDData）。</summary>
    Task<bool> ReportUnitIDData(string unitSn, StnRunningData data, Dictionary<string, object?> hash, ref string message);

    /// <summary>出站 OK 报工（原 ACC _report.ReportUnloadData）。</summary>
    Task<bool> ReportUnloadData(string unitSn, StnRunningData data, Dictionary<string, object?> hash, ref string message);

    /// <summary>出站 NG 报工（原 ACC _report.ReportNGWIPData）。</summary>
    Task<bool> ReportNGWIPData(string unitSn, StnRunningData data, Dictionary<string, object?> hash, ref string message);
}
