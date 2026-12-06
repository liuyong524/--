using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Stations;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MES.Platform.Tests;

public class DefaultStnProcessTests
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
    public async Task RunLoad_NewUnit_Creates_AndReturns_Ok()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var data = new StnRunningData { StationNo = "10", PartNo = "Fan-100" };
        var stn = new DefaultStnProcess(data, repo);
        var p = new LoadParam { UnitSN = "Fan-0001" };
        var code = await stn.RunLoadAsync(p);
        Assert.Equal(ResultCode.Ok, code);
        var u = await repo.GetByUnitSnAsync("Fan-0001");
        Assert.NotNull(u);
        Assert.Equal("Fan-100", u!.PartNo);
        Assert.Equal("10", u.CurrentOp);
    }

    [Fact]
    public async Task RunUnload_IsOk_Returns_Ok()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var data = new StnRunningData { StationNo = "10", PartNo = "Fan-100" };
        var stn = new DefaultStnProcess(data, repo);
        var code = await stn.RunUnloadAsync(new UnloadParam { UnitSN = "Fan-0001", IsOk = true });
        Assert.Equal(ResultCode.Ok, code);
    }

    [Fact]
    public async Task RunUnload_NotOk_Returns_UserDef150()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var data = new StnRunningData { StationNo = "10", PartNo = "Fan-100" };
        var stn = new DefaultStnProcess(data, repo);
        var code = await stn.RunUnloadAsync(new UnloadParam { UnitSN = "Fan-0001", IsOk = false });
        Assert.Equal(ResultCode.UserDef150, code);
    }
}