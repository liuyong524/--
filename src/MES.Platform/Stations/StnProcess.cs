using System.Text;
using Microsoft.Extensions.DependencyInjection;
using MES.Platform.Abstractions;
using MES.Platform.Data;

namespace MES.Platform.Stations;

public abstract class StnProcess
{
    protected StnRunningData Data { get; }
    protected IUnitRepository Repo { get; }

    /// <summary>自动下料开关：Load 成功后立即对同一工件执行 Unload（对齐原 ACC LoadWithAutoUnload）。</summary>
    protected bool AutoUnload { get; set; }

    /// <summary>进程级 BOM 配置库（脚本库经 IServerInit.Init 注册）。</summary>
    protected BomConfig Bom => BomConfig.Instance;

    /// <summary>托盘绑定仓储（宿主注入，可能为空）。</summary>
    protected IPalletRepository? PalletRepo => Data.Services?.GetService<IPalletRepository>();

    /// <summary>站点事件日志（宿主注入，可能为空）。</summary>
    protected IStnLogger? Log => Data.Services?.GetService<IStnLogger>();

    /// <summary>工厂报工服务（宿主注入；未注入时回退占位实现，保证流程可继续）。</summary>
    protected IReportService Report => Data.Services?.GetService<IReportService>() ?? DefaultReportService.Instance;

    /// <summary>当前机型 BOM：按工站当前机型(Data.PartNo)反查配置库（对齐原 ACC _data.PartNo.BomCfg）。</summary>
    protected BomCfg? CurrentBom
    {
        get
        {
            if (string.IsNullOrEmpty(Data.PartNo)) return null;
            return Bom.All.FirstOrDefault(b => b.PartNo == Data.PartNo);
        }
    }

    protected StnProcess(StnRunningData data, IUnitRepository repo)
    {
        Data = data;
        Repo = repo;
    }

    public async Task<ResultCode> RunLoadAsync(LoadParam param)
    {
        var read = await ReadLoadParam(param);
        if (read != ResultCode.Ok) return read;
        var acc = await ProcessLoad(param);
        if (acc == ResultCode.Ok && AutoUnload)
        {
            // 自动下料走完整 Unload 流程，确保绑定数据上载钩子无条件执行
            acc = await RunUnloadAsync(new UnloadParam
            {
                UnitSN = param.UnitSN,
                PartNo = param.PartNo,
                IsOk = true,
                RequireLoadOk = true,
                PalletSN = param.PalletSN,
                ComponentSN = param.ComponentSN,
                Plan = param.Plan,
                IsPreResolved = param.IsPreResolved
            });
        }
        return acc;
    }

    public async Task<ResultCode> RunUnloadAsync(UnloadParam param)
    {
        // 服务端已完成条码识别时，脚本不再重复解析托盘/子码
        var read = param.IsPreResolved ? ResultCode.Ok : await ReadUnloadParam(param);

        // 绑定与上载无条件执行：不受 Load OK 校验结果或 Unload OK/NOK 判定影响
        try
        {
            await ProcessUnloadBindingsAsync(param);
        }
        catch (Exception ex)
        {
            LogError(param.UnitSN, "Unload 条码绑定失败：" + ex.Message);
        }

        try
        {
            await UploadBindingDataAsync(param);
        }
        catch (Exception ex)
        {
            LogError(param.UnitSN, "Unload 绑定数据上载失败：" + ex.Message);
        }

        return read == ResultCode.Ok ? await ProcessUnload(param) : read;
    }

    public async Task<ResultCode> RunAssembleAsync(AssembleParam param)
    {
        var read = await ReadAssembleParam(param);
        return read == ResultCode.Ok ? await ProcessAssembleAsync(param) : read;
    }

    protected virtual Task<ResultCode> ReadLoadParam(LoadParam param) => Task.FromResult(ResultCode.Ok);
    protected virtual Task<ResultCode> ReadAssembleParam(AssembleParam param) => Task.FromResult(ResultCode.Ok);
    protected virtual Task<ResultCode> ReadUnloadParam(UnloadParam param) => Task.FromResult(ResultCode.Ok);

    protected virtual async Task<ResultCode> ProcessLoad(LoadParam param)
    {
        var partNo = string.IsNullOrEmpty(param.PartNo) ? Data.PartNo : param.PartNo;
        var existing = await Repo.GetByUnitSnAsync(param.UnitSN);

        // 基础防御：主码仍在任一工站中（已 Load 未 Unload）时禁止重复上料，
        // 不依赖机型/工艺路线是否配置，也不依赖脚本是否重写 ReadLoadParam。
        if (existing is not null && !string.IsNullOrEmpty(existing.CurrentOp))
        {
            LogWarn(param.UnitSN, $"重复上料被拒绝：条码当前在工站 {existing.CurrentOp}");
            return ResultCode.UserDef150;
        }

        if (existing is null)
        {
            var unit = new WipUnit
            {
                UnitSN = param.UnitSN,
                // 主条码机型由请求显式传入；未传则回退工站当前机型
                PartNo = partNo,
                CurrentOp = Data.StationNo,
                Status = 0,
                LastLoadTime = DateTime.Now
            };
            await Repo.SaveUnitAsync(unit);
        }
        else
        {
            // 按路线流转到下一工序的再次上料：刷新在站位置与上料时间
            existing.PartNo = partNo;
            existing.CurrentOp = Data.StationNo;
            existing.Status = 0;
            existing.LastLoadTime = DateTime.Now;
            await Repo.SaveUnitAsync(existing);
        }
        // 更新运行时统计（Monitor 实时展示）
        Data.Stat?.OnLoad(param.UnitSN, partNo);
        LogInfo(param.UnitSN, "Load 完成");
        return ResultCode.Ok;
    }

    protected virtual async Task<ResultCode> ProcessUnload(UnloadParam param)
    {
        // 更新运行时统计（Monitor 实时展示）
        Data.Stat?.OnUnload(param.UnitSN, param.IsOk);
        if (param.IsOk)
        {
            // 下料 OK：记录路由进度（已完成的工序）并离开产线，供上料按路线顺序校验
            var unit = await Repo.GetByUnitSnAsync(param.UnitSN);
            if (unit != null)
            {
                unit.LastUnloadOp = Data.Op;
                unit.LastUnloadTime = DateTime.Now;
                unit.CurrentOp = "";
                await Repo.SaveUnitAsync(unit);
            }
            LogInfo(param.UnitSN, "Unload 完成 (OK)");
            return ResultCode.Ok;
        }
        LogWarn(param.UnitSN, "Unload 判定 NOK");
        return ResultCode.UserDef150;
    }

    /// <summary>托盘绑定归属的产线号；默认取运行时产线，插件可重写为固定线号。</summary>
    protected virtual string BindingLineNo => Data.Line;

    /// <summary>
    /// Unload 条码绑定：默认把托盘码、零件码绑定到产品主码。
    /// 脚本可重写本方法定义业务绑定内容；异常由基类隔离，不影响 Unload 结果。
    /// </summary>
    protected virtual async Task ProcessUnloadBindingsAsync(UnloadParam param)
    {
        if (string.IsNullOrEmpty(param.UnitSN)) return;

        // 托盘码 -> 主码
        if (!string.IsNullOrEmpty(param.PalletSN) && PalletRepo is not null)
        {
            await PalletRepo.BindPalletAsync(BindingLineNo, param.PalletSN, param.UnitSN);
            LogInfo(param.UnitSN, $"绑定托盘[{param.PalletSN}] -> 主码[{param.UnitSN}]");
        }

        // 零件码 -> 主码
        var unit = await Repo.GetByUnitSnAsync(param.UnitSN);
        if (unit is null) return;
        foreach (var component in GetPartCodes(param))
        {
            var name = ResolvePartName(param, component);
            await Repo.BindComponentAsync(unit.Id, name, component);
            LogInfo(param.UnitSN, $"绑定零件[{name}:{component}] -> 主码[{param.UnitSN}]");
        }
    }

    /// <summary>
    /// 绑定数据上载：默认调用报工服务 ReportUnitIDData。脚本可重写以定制报文。
    /// 该钩子在 Unload 流程中无条件执行，失败只记录日志。
    /// </summary>
    protected virtual async Task UploadBindingDataAsync(UnloadParam param)
    {
        if (string.IsNullOrEmpty(param.UnitSN)) return;
        var hash = BuildBindingHash(param);
        var message = "";
        var ok = await Report.ReportUnitIDData(param.UnitSN, Data, hash, ref message);
        if (!ok)
            LogWarn(param.UnitSN, "绑定数据上载失败" + (string.IsNullOrEmpty(message) ? "" : "：" + message));
    }

    /// <summary>构造绑定数据上载报文；脚本可重写增减字段。</summary>
    protected virtual Dictionary<string, object?> BuildBindingHash(UnloadParam param)
        => new()
        {
            { "mainSN", param.UnitSN },
            { "palletSN", param.PalletSN },
            { "parts", GetPartCodes(param).ToList() },
            { "op", Data.Op },
            { "station", Data.StationNo },
            { "isOk", param.IsOk },
            { "requireLoadOk", param.RequireLoadOk }
        };

    /// <summary>取本步需要绑定的零件码：有分类计划时只取识别为 Part 的码，否则回退全部 ComponentSN。</summary>
    private static IEnumerable<string> GetPartCodes(UnloadParam param)
    {
        if (param.Plan is not null)
            return param.Plan.Parts.Select(x => x.Code).Where(x => !string.IsNullOrEmpty(x));
        return param.ComponentSN.Where(x => !string.IsNullOrEmpty(x));
    }

    /// <summary>解析零件码的物料名称：优先分类计划中的定义名，其次 BOM 规则，最后回退“零件码”。</summary>
    private string ResolvePartName(UnloadParam param, string componentSn)
    {
        var planned = param.Plan?.Parts.FirstOrDefault(x => x.Code == componentSn);
        if (planned is not null && !string.IsNullOrEmpty(planned.PartName))
            return planned.PartName;
        var bomItem = GetBomItemByBarcode(componentSn);
        if (bomItem is not null && !string.IsNullOrEmpty(bomItem.IdName))
            return bomItem.IdName;
        return "零件码";
    }

    /// <summary>
    /// 装配（独立可选步骤）：运行于 Load 成功之后、Unload 之前，把本步扫描的零件码标定(绑定)到已上料的主条码上。
    /// 默认实现遍历 ComponentSN 逐个装配，物料名按当前机型 BOM 的 IDPattern 自动识别，无法识别则回退通用名"零件码"；
    /// 脚本可重写本方法以定制装配动作（如指定物料名、校验数量、装配报工等）。
    /// </summary>
    protected virtual async Task<ResultCode> ProcessAssembleAsync(AssembleParam param)
    {
        foreach (var comp in param.ComponentSN)
        {
            if (string.IsNullOrEmpty(comp)) continue;
            if (await AssembleAsync(param.UnitSN, comp))
                LogInfo(param.UnitSN, "装配零件 " + comp + " 到主条码 " + param.UnitSN);
        }
        return ResultCode.Ok;
    }

    // ---- 便捷日志（底层封装） ----
    protected void LogInfo(string unitSn, string message) => Log?.Log(Data.StationNo, unitSn, StnLogLevel.Success, message);
    protected void LogWarn(string unitSn, string message) => Log?.Log(Data.StationNo, unitSn, StnLogLevel.Warning, message);
    protected void LogError(string unitSn, string message) => Log?.Log(Data.StationNo, unitSn, StnLogLevel.Error, message);

    /// <summary>自动换型：更新本工站当前机型（对齐原 ACC ChangePartNo）。</summary>
    protected void ChangePartNo(string partNo) => Data.PartNo = partNo;

    // ---- 便捷查询（底层封装，对齐原 ACCToMES 内部方法） ----

    /// <summary>子码查主码：通过组件条码反查所属主条码（对齐原 ACC ACCToMES.GetUnitSn）。</summary>
    protected async Task<string?> GetUnitSnAsync(string componentSn)
    {
        if (string.IsNullOrEmpty(componentSn)) return null;
        var unit = await Repo.GetByComponentSnAsync(componentSn);
        return unit?.UnitSN;
    }

    /// <summary>按物料语义名(IDName)获取 BOM 条目；partTypeId 为空时用当前机型 BOM（对齐原 BomCfg.GetBomItemCfgByIDName）。</summary>
    protected BomItemCfg? GetBomItemByIDName(string idName, string? partTypeId = null)
    {
        var bom = ResolveBom(partTypeId);
        return bom?.GetBomItemCfgByIDName(idName);
    }

    /// <summary>按条码匹配 BOM 条目：用 IDPattern 正则反查物料（对齐原 ACC 报工/绑码取法）。</summary>
    protected BomItemCfg? GetBomItemByBarcode(string componentSn, string? partTypeId = null)
    {
        var bom = ResolveBom(partTypeId);
        return bom?.GetBomItemByBarcode(componentSn);
    }

    /// <summary>匹配 BOM 条码规则后绑定组件；规则不匹配返回 false（绑定失败不影响主流程）。</summary>
    protected async Task<bool> BindComponentIfMatchAsync(WipUnit unit, string idName, string componentSn, string? partTypeId = null)
    {
        var item = GetBomItemByIDName(idName, partTypeId);
        if (item is null || !item.IsMatch(componentSn)) return false;
        await Repo.BindComponentAsync(unit.Id, idName, componentSn);
        return true;
    }

    /// <summary>
    /// 装配：把零件码(组件码)标定(绑定)到主条码上，供脚本在"装配步骤"(Load 之后 Unload 之前)中完成"零件装配到主件"。
    /// 物料名(idName)优先用显式传入值；未传入时按当前机型 BOM 的 IDPattern 反查物料，仍无法识别则回退通用名"零件码"。
    /// 主条码不存在或零件码为空时返回 false（装配失败，不阻断主流程）。
    /// </summary>
    protected async Task<bool> AssembleAsync(string unitSn, string componentSn, string? idName = null)
    {
        if (string.IsNullOrEmpty(unitSn) || string.IsNullOrEmpty(componentSn))
            return false;
        var unit = await Repo.GetByUnitSnAsync(unitSn);
        if (unit is null)
            return false;
        var name = string.IsNullOrEmpty(idName) ? GetBomItemByBarcode(componentSn)?.IdName : idName;
        name = string.IsNullOrEmpty(name) ? "零件码" : name;
        await Repo.BindComponentAsync(unit.Id, name, componentSn);
        return true;
    }

    /// <summary>当前工站 OP/工站号（对齐原 ACC ACCToMES.GetStnAndOp）。</summary>
    protected void GetStnAndOp(out string op, out string stn)
    {
        op = Data.Op;
        stn = Data.StationNo;
    }

    /// <summary>获取操作员 ID：占位返回默认员工（对齐原 ACC OPeratorLog 未登录时的默认值 7058594）。</summary>
    protected string GetOperator() => "7058594";

    /// <summary>读机型标签值（对齐原 ACC PartTypeTagProcess.GetPartTypeTagValue，如 Name/Model/Number/PrintBarCodeLabel）。</summary>
    protected string? GetTagValue(string tagName) => CurrentBom?.GetTagValue(tagName);

    /// <summary>读工站运行变量；未设置返回 null（对齐原 ACC _data.PartNo.Variables）。</summary>
    protected string? GetVariable(string key)
        => !string.IsNullOrEmpty(key) && Data.Variables.TryGetValue(key, out var v) ? v : null;

    /// <summary>写工站运行变量（对齐原 ACC _data.PartNo.Variables[key]=value）。</summary>
    protected void SetVariable(string key, string value)
    {
        if (string.IsNullOrEmpty(key)) return;
        Data.Variables[key] = value ?? "";
    }

    /// <summary>过程参数格式化：输出"!名称,N,值"串接（对齐原 ACC ACCToMES.GetProcData）。</summary>
    protected string FormatProcData(UnloadParam param)
    {
        var sb = new StringBuilder();
        foreach (var kv in param.NReal)
        {
            var value = kv.Value;
            var name = string.IsNullOrEmpty(value.DataCfgName) ? kv.Key : value.DataCfgName;
            sb.Append('!').Append(name).Append(",N,").Append(value.Value);
        }
        return sb.ToString();
    }

    /// <summary>解析 BOM：优先按 PartTypeID，否则回退当前机型 BOM。</summary>
    private BomCfg? ResolveBom(string? partTypeId)
    {
        if (!string.IsNullOrEmpty(partTypeId)) return Bom.Get(partTypeId);
        return CurrentBom;
    }
}
