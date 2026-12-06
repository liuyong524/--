using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.BydC;

/// <summary>
/// 支线 B 段首站：主条码为转子轴，副条码为铁芯(*5)。
/// 对齐原 ACC BYD_B020：Load 绑定转子轴，Unload 绑定转子轴 + 铁芯。
/// </summary>
public class BydB020 : StnProcess_BydC
{
    public BydB020(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
    }

    /// <summary>Load 只建/取 WIP 单元，不在 Load 阶段建立条码绑定。</summary>
    protected override async Task<ResultCode> ProcessLoad(LoadParam param)
        => await base.ProcessLoad(param);

    /// <summary>Unload 由脚本定义绑定数据：转子轴 + 铁芯。</summary>
    protected override async Task ProcessUnloadBindingsAsync(UnloadParam param)
    {
        if (string.IsNullOrEmpty(param.UnitSN)) return;
        var unit = await Repo.GetByUnitSnAsync(param.UnitSN);
        if (unit is null) return;

        await Repo.BindComponentAsync(unit.Id, "转子轴", param.UnitSN);
        foreach (var iron in param.ComponentSN.Where(s => !string.IsNullOrEmpty(s)))
            await Repo.BindComponentAsync(unit.Id, "铁芯", iron);
        LogInfo(param.UnitSN, $"Unload 绑定转子轴及铁芯 {param.ComponentSN.Count} 个");
    }
}