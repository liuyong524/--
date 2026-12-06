using MES.Platform.Data;

namespace MES.Platform.Stations;

/// <summary>默认工站实现，承载基类的默认流程行为，亦作为测试与脚本扫描的载体。</summary>
public class DefaultStnProcess : StnProcess
{
    public DefaultStnProcess(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
    }
}