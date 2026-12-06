using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.FanLine;

public class Stn15 : StnProcess
{
    public Stn15(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
    }

    protected override async Task<ResultCode> ReadLoadParam(LoadParam param)
    {
        if (param.IsPreResolved) return ResultCode.Ok;
        var main = await Repo.GetByComponentSnAsync(param.UnitSN);
        return main == null ? ResultCode.UserDef150 : ResultCode.Ok;
    }
}