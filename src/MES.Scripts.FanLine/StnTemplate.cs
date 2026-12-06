using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.FanLine;

/// <summary>
/// 全面功能工站脚本模板。
/// 覆盖 <see cref="StnProcess"/> 三阶段（Load / Assemble / Unload）的全部可重写钩子，
/// 并演示 BOM 校验、自动换型、托盘解析、子码反查、按 BOM 规则绑码、进/出站报工、过程参数等高级能力。
/// 本类可直接被 plugins 扫描选中；也可作为范本，复制后按工位业务改写。
/// </summary>
public class StnTemplate : StnProcess
{
    // ==== 能力开关（按工位业务调整，均不启用时即为最简三阶段流程）====

    /// <summary>托盘绑定归属的产线号（托盘能力用，对齐 BydC 的 LineNo）。</summary>
    private const string LineNo = "FanLine";

    /// <summary>
    /// 主条码是否为托盘号：true 时 Load/Unload 把主条码视为托盘号，
    /// 经 <see cref="IPalletRepository"/> 换为所装载的工件条码（对齐原 ACC getUnitSnByPalletTag）。
    /// </summary>
    protected bool GetUnitSnByPalletTag { get; set; }

    /// <summary>
    /// 扫描号是否为子码：true 时把接收的条码视为组件/副条码，
    /// 经 <see cref="StnProcess.GetUnitSnAsync(string)"/> 反查所属工件主条码（对齐 Stn80 场景）。
    /// </summary>
    protected bool ResolveByComponent { get; set; }

    public StnTemplate(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
        // 自动下料：Load 成功后立即对同一工件执行一次 Unload(OK)，
        // 适合"扫一个码即完成一道工序"的站位；绝大多数站位保持 false。
        AutoUnload = false;
    }

    /// <summary>
    /// 把托盘号解析为所装载的工件条码；未注入托盘仓储或托盘号为空时返回空串。
    /// </summary>
    protected async Task<string> ResolvePalletAsync(string palletNo)
    {
        if (PalletRepo is null || string.IsNullOrEmpty(palletNo))
            return "";
        return await PalletRepo.GetUnitSnAsync(LineNo, palletNo) ?? "";
    }

    // ==== 第一阶段：进站 Load（读参 -> 处理）====

    /// <summary>
    /// Load 参数预处理：入库/绑码前的参数校验与转换。
    /// 顺序：BOM 校验 -> 自动换型 -> 托盘/子码解析。
    /// </summary>
    protected override async Task<ResultCode> ReadLoadParam(LoadParam param)
    {
        // 1) BOM 校验：设备报文携带 PartTypeID 时，校验该型号已在配置库注册；
        //    未注册直接拒绝（对齐 ResultCode.Load_NotExist_PartTypeID），防止脏型号流进产线。
        if (!string.IsNullOrEmpty(param.PartTypeID) && !Bom.Contains(param.PartTypeID))
            return ResultCode.Load_NotExist_PartTypeID;

        // 2) 自动换型：设备发来的显示型号与当前工站型号不同时切换（对齐原 ACC ChangePartNo）。
        var cfg = Bom.Get(param.PartTypeID);
        if (cfg is not null && cfg.PartNo != Data.PartNo)
        {
            ChangePartNo(cfg.PartNo);
            LogWarn(param.UnitSN, "自动换型为 " + cfg.PartNo);
        }

        // 3) 条码换算：服务端已完成自动识别时不再重复解析
        if (param.IsPreResolved) return ResultCode.Ok;

        // 托盘解析与子码反查二选一（开启其一即可；同时开启时按托盘优先）。
        if (GetUnitSnByPalletTag)
        {
            // 把主条码当托盘号，换取装载的工件条码；无法解析则失败。
            var unit = await ResolvePalletAsync(param.UnitSN);
            if (string.IsNullOrEmpty(unit))
                return ResultCode.Load_NotExist_UnitSN;
            LogInfo(param.UnitSN, "Load 托盘 " + param.UnitSN + " 解析为工件 " + unit);
            param.UnitSN = unit;
        }
        else if (ResolveByComponent)
        {
            // 把主条码当子码，反查所属工件主条码。
            var main = await GetUnitSnAsync(param.UnitSN);
            if (string.IsNullOrEmpty(main))
                return ResultCode.UserDef150;
            LogInfo(param.UnitSN, "Load 子码 " + param.UnitSN + " 解析为主条码 " + main);
            param.UnitSN = main;
        }

        return ResultCode.Ok;
    }

    /// <summary>
    /// Load 主体：建立（或刷新）在制单元并进站报工。
    /// </summary>
    protected override async Task<ResultCode> ProcessLoad(LoadParam param)
    {
        // 1) 复用基类逻辑建/取 WIP 单元并刷新在站位置、上料时间与实时统计。
        var baseResult = await base.ProcessLoad(param);
        if (baseResult != ResultCode.Ok)
            return baseResult;

        // 2) 进站报工（未对接工厂 MES 时走默认占位实现，返回 true）。
        var hash = new Dictionary<string, object?>
        {
            { "op", Data.Op },
            { "station", Data.StationNo },
        };
        string reportMsg = "";
        await Report.ReportLoadData(param.UnitSN, Data, hash, ref reportMsg);

        return ResultCode.Ok;
    }

    // ==== 装配步骤（独立可选）：Load 之后、Unload 之前 ====

    /// <summary>
    /// 装配（独立可选步骤）：把本步扫描的零件码标定(绑定)到已上料的主条码上。
    /// 独立于 Load/Unload，由 REST 端点 /api/stations/{stationNo}/assemble 单独触发。
    /// 主码来自 Load 上料的主条码；零件码(副条码)由本步报文 ComponentSN 携带。
    /// 不重写本方法时走基类默认装配（遍历 ComponentSN，按 BOM IDPattern 自动识别物料名）；此处重写以演示可定制。
    /// </summary>
    protected override async Task<ResultCode> ProcessAssembleAsync(AssembleParam param)
    {
        // 主码存在性校验：装配前确保工件已上料（Load 之后）。
        if (await Repo.GetByUnitSnAsync(param.UnitSN) is null)
            return ResultCode.Load_NotExist_UnitSN;

        // 逐个装配：不传物料名时按当前机型 BOM 的 IDPattern 自动识别；也可显式指定，如 AssembleAsync(param.UnitSN, comp, "风扇总成码")。
        foreach (var comp in param.ComponentSN)
        {
            if (string.IsNullOrEmpty(comp))
                continue;
            if (await AssembleAsync(param.UnitSN, comp))
                LogInfo(param.UnitSN, "装配零件 " + comp + " 到主条码 " + param.UnitSN);
        }

        return ResultCode.Ok;
    }

    // ==== 第三阶段：出站 Unload（读参 -> 处理）====

    /// <summary>
    /// Unload 参数预处理：与 Load 一致的托盘/子码解析，确保下料针对正确的工件主条码。
    /// </summary>
    protected override async Task<ResultCode> ReadUnloadParam(UnloadParam param)
    {
        if (param.IsPreResolved) return ResultCode.Ok;
        if (GetUnitSnByPalletTag)
        {
            var unit = await ResolvePalletAsync(param.UnitSN);
            if (string.IsNullOrEmpty(unit))
                return ResultCode.Load_NotExist_UnitSN;
            param.UnitSN = unit;
        }
        else if (ResolveByComponent)
        {
            var main = await GetUnitSnAsync(param.UnitSN);
            if (string.IsNullOrEmpty(main))
                return ResultCode.UserDef150;
            param.UnitSN = main;
        }

        return ResultCode.Ok;
    }

    /// <summary>
    /// Unload 主体：格式化过程参数并按判定结果报工（OK/NG），
    /// 最后交由基类完成路由进度与实时统计收尾。
    /// </summary>
    protected override async Task<ResultCode> ProcessUnload(UnloadParam param)
    {
        // 1) 过程参数：把 Unload 带过来的实测值格式化为"!名称,N,值"上报串。
        var procData = FormatProcData(param);

        // 2) 出站报工：按判定结果走 OK 或 NG 报工入口。
        var hash = new Dictionary<string, object?>
        {
            { "op", Data.Op },
            { "station", Data.StationNo },
            { "procData", procData },
        };
        string reportMsg = "";
        if (param.IsOk)
            await Report.ReportUnloadData(param.UnitSN, Data, hash, ref reportMsg);
        else
            await Report.ReportNGWIPData(param.UnitSN, Data, hash, ref reportMsg);

        // 3) 基类收尾：更新实时统计；OK 时记录路由进度并清空在站位置，NG 时返回默认失败码。
        return await base.ProcessUnload(param);
    }
}