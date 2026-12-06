using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.BydC;

/// <summary>
/// 主线 D 段首站：扫托盘和定子壳体进行绑定并自动 unload。
/// 对齐原 ACC BYD_D015（getUnitSNByPalletTag=false + LoadWithAutoUnload）。
/// </summary>
public class BydD015 : StnProcess_BydPallet
{
    public BydD015(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
        GetUnitSnByPalletTag = false; // 本工位主条码即工件，不按托盘解析
        AutoUnload = true;            // 对齐原 LoadWithAutoUnload
    }

    /// <summary>load 主条码为定子壳体码，副条码为托盘 -> 绑定托盘与工件。</summary>
    protected override async Task<ResultCode> ReadLoadParam(LoadParam param)
    {
        var rs = await base.ReadLoadParam(param);
        if (rs != ResultCode.Ok) return rs;

        // Load 只校验与记录，不在 Load 阶段建立绑定；绑定由 Unload 钩子完成
        var palletNo = !string.IsNullOrEmpty(param.PalletSN)
            ? param.PalletSN
            : (param.ComponentSN.FirstOrDefault() ?? "");
        param.PalletSN = palletNo;
        param.ComponentSN.Clear();
        return ResultCode.Ok;
    }
}