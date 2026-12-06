using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.BydC;

/// <summary>
/// 支线 C 段末站：接收机器人抓来的件进行 load，经基类 <see cref="StnProcess_BydPallet"/> 把托盘号解析为装载的支线主条码。
/// 对齐原 ACC BYD_C030：Load/Unload 时根据托盘转换支线主条码。
/// 下一站流向改为独立的"按条码查询下一站/机型"接口（LineManager.QueryNextStepAsync），不再作为工站步骤。
/// </summary>
public class BydC030 : StnProcess_BydPallet
{
    public BydC030(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
    }
}