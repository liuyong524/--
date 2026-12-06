using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.BydC;

/// <summary>
/// BYD-C 产线通用工站基类：BOM 校验 + 自动换型。
/// 对齐原 ACC StnProcess_BYD_C：Load 时按设备发送的型号自动换 ACC 型号，
/// 并校验该型号已在 BOM 配置库注册（PLC 设备配置除外）。
/// </summary>
public abstract class StnProcess_BydC : StnProcess
{
    protected StnProcess_BydC(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
    }

    /// <summary>Load 前处理：校验 BOM 存在；设备发送的型号与当前不同则自动换型。</summary>
    protected override async Task<ResultCode> ReadLoadParam(LoadParam param)
    {
        // BOM 校验：型号未注册直接拒绝（对齐原 ACC Load_NotExist_PartTypeID）
        if (!string.IsNullOrEmpty(param.PartTypeID) && !Bom.Contains(param.PartTypeID))
            return ResultCode.Load_NotExist_PartTypeID;

        // 自动换型：设备发送的显示型号与当前工站型号不同则切换（对齐原 ACC ChangePartNo）
        var cfg = Bom.Get(param.PartTypeID);
        if (cfg is not null && cfg.PartNo != Data.PartNo)
        {
            ChangePartNo(cfg.PartNo);
            LogWarn(param.UnitSN, "Auto Model change to " + cfg.PartNo);
        }
        return ResultCode.Ok;
    }
}