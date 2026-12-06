using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;

namespace MES.Scripts.FanLine;

public class Stn10 : StnProcess
{
    public Stn10(StnRunningData data, IUnitRepository repo) : base(data, repo)
    {
    }

    protected override async Task<ResultCode> ProcessLoad(LoadParam param)
    {
        var unit = await Repo.GetByUnitSnAsync(param.UnitSN);
        if (unit == null)
        {
            unit = new WipUnit
            {
                UnitSN = param.UnitSN,
                PartNo = Data.PartNo,
                CurrentOp = Data.StationNo,
                Status = 0,
                LastLoadTime = DateTime.Now
            };
            await Repo.SaveUnitAsync(unit);
        }

        if (param.ComponentSN != null)
        {
            foreach (var sub in param.ComponentSN)
            {
                if (!string.IsNullOrEmpty(sub))
                    await Repo.BindComponentAsync(unit.Id, "风扇总成码", sub);
            }
        }

        return ResultCode.Ok;
    }
}