using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.FanLine;

public class Stn80 : StnProcess
{
    public Stn80(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
    }

    protected override async Task<ResultCode> ReadLoadParam(LoadParam param)
    {
        if (param.IsPreResolved) return ResultCode.Ok;
        var main = await Repo.GetByComponentSnAsync(param.UnitSN);
        if (main == null)
            return ResultCode.UserDef150;

        param.UnitSN = main.UnitSN;
        return ResultCode.Ok;
    }
}