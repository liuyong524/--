using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.BydC;

/// <summary>
/// 主线 D 段中间站：C030 下料流转后会将 C 段的托盘号以副条码形式发送，
/// 本工位 Load/Unload 时把副条码按 C 段托盘解析为所装载的工件条码。
/// 对齐原 ACC BYD_D080。
/// </summary>
public class BydD080 : StnProcess_BydPallet
{
    private string _palleSN = "";

    public BydD080(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
    }

    /// <summary>load 获取 C 段托盘的主条码作为副条码绑定。</summary>
    protected override async Task<ResultCode> ReadLoadParam(LoadParam param)
    {
        var rs = await base.ReadLoadParam(param);
        if (rs != ResultCode.Ok) return rs;
        if (param.ComponentSN.Count > 0)
        {
            _palleSN = param.ComponentSN[0];
            param.ComponentSN[0] = await ResolvePalletAsync(param.ComponentSN[0]);
            LogInfo(param.UnitSN, $"Load 接收的C段托盘号为[{_palleSN}],装载的C段unit为[{param.ComponentSN[0]}]");
        }
        return ResultCode.Ok;
    }

    /// <summary>C 段托盘属于辅助码，不绑定到当前主码；绑定由 C 段工站负责。</summary>
    protected override Task ProcessUnloadBindingsAsync(UnloadParam param) => Task.CompletedTask;

    /// <summary>unload 同理：副条码按 C 段托盘解析为工件条码。</summary>
    protected override async Task<ResultCode> ReadUnloadParam(UnloadParam param)
    {
        var rs = await base.ReadUnloadParam(param);
        if (rs != ResultCode.Ok) return rs;
        if (param.ComponentSN.Count > 0)
        {
            _palleSN = param.ComponentSN[0];
            param.ComponentSN[0] = await ResolvePalletAsync(param.ComponentSN[0]);
            LogInfo(param.UnitSN, $"UnLoad 接收的C段托盘号为[{_palleSN}],装载的C段unit为[{param.ComponentSN[0]}]");
        }
        return ResultCode.Ok;
    }
}