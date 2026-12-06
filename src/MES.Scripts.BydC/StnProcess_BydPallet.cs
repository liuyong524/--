using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.BydC;

/// <summary>
/// BYD-C 托盘工站基类：根据托盘码解析所装载的工件条码。
/// 对齐原 ACC StnProcess_BYD_Pallet：Load/Unload 时若开启托盘解析，
/// 将主条码视为托盘号，经 IPalletRepository 换为装载的工件条码。
/// </summary>
public abstract class StnProcess_BydPallet : StnProcess_BydC
{
    /// <summary>是否需通过托盘码获取工件的标识（对齐原 getUnitSNByPalletTag）。</summary>
    protected bool GetUnitSnByPalletTag { get; set; } = true;

    /// <summary>最近一次接收的托盘码。</summary>
    protected string PalletCode { get; set; } = "";

    /// <summary>托盘绑定归属的产线号（对齐原 PalletModel.LineNo = "BYD-C"）。</summary>
    protected string LineNo { get; set; } = "BYD-C";

    /// <summary>Unload 托盘绑定使用 BYD-C 固定线号。</summary>
    protected override string BindingLineNo => LineNo;

    protected StnProcess_BydPallet(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
    }

    /// <summary>解析托盘号 -> 装载的工件条码（未绑定或未注入仓储时返回空串）。</summary>
    protected async Task<string> ResolvePalletAsync(string palletNo)
    {
        if (PalletRepo is null || string.IsNullOrEmpty(palletNo)) return "";
        return await PalletRepo.GetUnitSnAsync(LineNo, palletNo) ?? "";
    }

    protected override async Task<ResultCode> ReadLoadParam(LoadParam param)
    {
        var rs = await base.ReadLoadParam(param);
        if (rs != ResultCode.Ok) return rs;
        // 服务端已完成条码自动识别时不再重复按托盘解析
        if (param.IsPreResolved) return ResultCode.Ok;
        if (GetUnitSnByPalletTag)
        {
            PalletCode = param.UnitSN;
            param.UnitSN = await ResolvePalletAsync(param.UnitSN);
            LogInfo(param.UnitSN, $"Load 接收的托盘号为[{PalletCode}],装载的unit为[{param.UnitSN}]");
        }
        return ResultCode.Ok;
    }

    protected override async Task<ResultCode> ReadUnloadParam(UnloadParam param)
    {
        var rs = await base.ReadUnloadParam(param);
        if (rs != ResultCode.Ok) return rs;
        if (param.IsPreResolved) return ResultCode.Ok;
        if (GetUnitSnByPalletTag)
        {
            PalletCode = param.UnitSN;
            param.UnitSN = await ResolvePalletAsync(param.UnitSN);
            LogInfo(param.UnitSN, $"UnLoad 接收的托盘号为[{PalletCode}],装载的unit为[{param.UnitSN}]");
        }
        return ResultCode.Ok;
    }
}