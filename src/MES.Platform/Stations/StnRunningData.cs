using MES.Platform.Line;

namespace MES.Platform.Stations;

public class StnRunningData
{
    public string StationNo { get; set; } = "";
    public string PartNo { get; set; } = "";
    public string Line { get; set; } = "";

    /// <summary>当前工站挂载的工序(OP)：下料 OK 时用于记录路由进度（由宿主调度时注入）。</summary>
    public string Op { get; set; } = "";

    /// <summary>运行时服务容器：供脚本解析托盘仓储/站点日志等服务，由宿主在调度时注入。</summary>
    public IServiceProvider? Services { get; set; }

    /// <summary>工站运行时统计（进程内共享，供 Monitor 实时展示；宿主注入，可能为空）。</summary>
    public StationRuntimeStat? Stat { get; set; }

    /// <summary>工站运行变量（对齐原 ACC _data.PartNo.Variables）：脚本钩子间共享跨阶段数据（如主条码/总成码）。</summary>
    public Dictionary<string, string> Variables { get; set; } = new();
}