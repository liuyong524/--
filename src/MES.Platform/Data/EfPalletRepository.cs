using Microsoft.EntityFrameworkCore;

namespace MES.Platform.Data;

/// <summary>托盘绑定仓储的 EF 实现：LineNo+PalletNo 唯一，重复绑定为覆盖。</summary>
public class EfPalletRepository : IPalletRepository
{
    private readonly MesDbContext _ctx;

    public EfPalletRepository(MesDbContext ctx)
    {
        _ctx = ctx;
    }

    public async Task BindPalletAsync(string lineNo, string palletNo, string sn3)
    {
        var existing = await _ctx.PalletBindings
            .FirstOrDefaultAsync(x => x.LineNo == lineNo && x.PalletNo == palletNo);
        if (existing is null)
        {
            _ctx.PalletBindings.Add(new PalletBinding
            {
                LineNo = lineNo,
                PalletNo = palletNo,
                SN3 = sn3,
                CreatedAt = DateTime.Now
            });
        }
        else
        {
            existing.SN3 = sn3;
            existing.CreatedAt = DateTime.Now;
        }
        await _ctx.SaveChangesAsync();
    }

    public async Task<string?> GetUnitSnAsync(string lineNo, string palletNo)
        => (await _ctx.PalletBindings
            .FirstOrDefaultAsync(x => x.LineNo == lineNo && x.PalletNo == palletNo))?.SN3;

    public async Task<bool> UnbindAsync(string lineNo, string palletNo)
    {
        var row = await _ctx.PalletBindings
            .FirstOrDefaultAsync(x => x.LineNo == lineNo && x.PalletNo == palletNo);
        if (row is null) return false;
        _ctx.PalletBindings.Remove(row);
        await _ctx.SaveChangesAsync();
        return true;
    }
}