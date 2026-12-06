using Microsoft.EntityFrameworkCore;

namespace MES.Platform.Data;

public class EfUnitRepository : IUnitRepository
{
    private readonly MesDbContext _ctx;

    public EfUnitRepository(MesDbContext ctx)
    {
        _ctx = ctx;
    }

    public async Task<WipUnit?> GetByUnitSnAsync(string unitSn)
    {
        return await _ctx.WipUnits
            .Include(x => x.UnitIds)
            .FirstOrDefaultAsync(x => x.UnitSN == unitSn);
    }

    public async Task<WipUnit?> GetByComponentSnAsync(string componentSn)
    {
        return await _ctx.WipUnits
            .Include(x => x.UnitIds)
            .FirstOrDefaultAsync(x => x.UnitIds.Any(u => u.IdValue == componentSn));
    }

    public async Task SaveUnitAsync(WipUnit unit)
    {
        var existing = await _ctx.WipUnits.FirstOrDefaultAsync(x => x.UnitSN == unit.UnitSN);
        if (existing is null)
        {
            _ctx.WipUnits.Add(unit);
        }
        else
        {
            // 将存在的实体 Id 回写，避免调用方后续引用 unit.Id 得到 0 造成外键问题。
            unit.Id = existing.Id;
            existing.PartNo = unit.PartNo;
            existing.CurrentOp = unit.CurrentOp;
            existing.Status = unit.Status;
            existing.LastLoadTime = unit.LastLoadTime;
            existing.LastUnloadTime = unit.LastUnloadTime;
            existing.LastUnloadOp = unit.LastUnloadOp;
        }
        await _ctx.SaveChangesAsync();
    }

    public async Task BindComponentAsync(long unitRef, string idName, string idValue)
    {
        _ctx.UnitIds.Add(new UnitId
        {
            UnitIdRef = unitRef,
            IdName = idName,
            IdValue = idValue,
            Sn = idValue,
            CTime = DateTime.UtcNow,
        });
        await _ctx.SaveChangesAsync();
    }

    public async Task CommitAsync()
    {
        await _ctx.SaveChangesAsync();
    }

    public async Task<List<WipUnit>> GetRecentUnitsAsync(int take)
    {
        return await _ctx.WipUnits
            .OrderByDescending(x => x.Id)
            .Take(take)
            .ToListAsync();
    }

    public async Task<List<WipUnit>> GetUnitsByOpsAsync(IEnumerable<string> ops, int take)
    {
        var opList = ops.Distinct().ToList();
        if (opList.Count == 0) return new List<WipUnit>();
        return await _ctx.WipUnits
            .Where(x => opList.Contains(x.CurrentOp))
            .OrderByDescending(x => x.Id)
            .Take(take)
            .ToListAsync();
    }
}