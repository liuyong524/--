namespace MES.Platform.Stations;

/// <summary>
/// 默认报工占位实现：未对接工厂 MES 时保证三阶段流程可继续（返回 true）。
/// 若脚本通过 IServiceProvider 注入 IReportService 则优先使用注入实现，否则回退本占位。
/// </summary>
public class DefaultReportService : IReportService
{
    public static DefaultReportService Instance { get; } = new();

    private DefaultReportService()
    {
    }

    public Task<bool> ReportLoadData(string unitSn, StnRunningData data, Dictionary<string, object?> hash, ref string message)
    {
        message = "DONE"; // 占位成功
        return Task.FromResult(true);
    }

    public Task<bool> ReportUnitIDData(string unitSn, StnRunningData data, Dictionary<string, object?> hash, ref string message)
    {
        message = "DONE";
        return Task.FromResult(true);
    }

    public Task<bool> ReportUnloadData(string unitSn, StnRunningData data, Dictionary<string, object?> hash, ref string message)
    {
        message = "DONE";
        return Task.FromResult(true);
    }

    public Task<bool> ReportNGWIPData(string unitSn, StnRunningData data, Dictionary<string, object?> hash, ref string message)
    {
        message = "DONE";
        return Task.FromResult(true);
    }
}
