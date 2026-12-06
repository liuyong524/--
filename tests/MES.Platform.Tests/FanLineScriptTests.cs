using MES.Platform.Abstractions; using MES.Platform.Data; using MES.Platform.Stations;
using Microsoft.EntityFrameworkCore; using Xunit;
public class FanLineScriptTests
{
    private static MesDbContext NewCtx()
    {
        var o = new DbContextOptionsBuilder<MesDbContext>().UseSqlite("DataSource=:memory:");
        var ctx = new MesDbContext(o.Options);
        ctx.Database.OpenConnection();
        ctx.Database.EnsureCreated();
        return ctx;
    }
    [Fact]
    public async Task Stn80_LoadByComponent_ResolvesToMainSn()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        await repo.SaveUnitAsync(new WipUnit { UnitSN = "MAIN-001", PartNo = "P", Status = 0 });
        var main = await repo.GetByUnitSnAsync("MAIN-001");
        Assert.NotNull(main);
        await repo.BindComponentAsync(main.Id, "扇叶码", "BLADE-001");
        var data = new StnRunningData { StationNo = "80", PartNo = "P" };
        var stn = new MES.Scripts.FanLine.Stn80(data, repo);
        var p = new LoadParam { UnitSN = "BLADE-001" };
        var code = await stn.RunLoadAsync(p);
        Assert.Equal(ResultCode.Ok, code);
        Assert.Equal("MAIN-001", p.UnitSN); // 子码已转主码
    }
}