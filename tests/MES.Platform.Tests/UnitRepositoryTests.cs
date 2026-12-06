using MES.Platform.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

public class UnitRepositoryTests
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
    public async Task Save_Then_Get_Returns_Unit()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var u = new WipUnit { UnitSN = "U-1", PartNo = "P-1", Status = 0 };
        await repo.SaveUnitAsync(u);
        var got = await repo.GetByUnitSnAsync("U-1");
        Assert.NotNull(got);
        Assert.Equal("U-1", got.UnitSN);
    }

    [Fact]
    public async Task GetRecentUnits_Returns_Latest_First()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        for (int i = 1; i <= 3; i++)
        {
            await repo.SaveUnitAsync(new WipUnit { UnitSN = $"U-{i}", PartNo = "P-1", Status = 0 });
        }

        var recent = await repo.GetRecentUnitsAsync(2);

        Assert.Equal(2, recent.Count);
        Assert.Equal("U-3", recent[0].UnitSN);
        Assert.Equal("U-2", recent[1].UnitSN);
    }

    [Fact]
    public async Task Save_Existing_Unit_WriteBacks_NotNullableId()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var u = new WipUnit { UnitSN = "U-X", PartNo = "P-1", Status = 0 };
        await repo.SaveUnitAsync(u);
        var firstId = u.Id;
        Assert.NotEqual(0, firstId); // 首次插入后应已分配 Id

        // 修改字段触发更新分支
        var copy = new WipUnit { UnitSN = "U-X", PartNo = "P-2", Status = 5 };
        await repo.SaveUnitAsync(copy);

        Assert.NotEqual(0, copy.Id);          // Id 已被回写
        Assert.Equal(firstId, copy.Id);       // 与已存在记录一致，避免外键=0

        var got = await repo.GetByUnitSnAsync("U-X");
        Assert.Equal("P-2", got!.PartNo);
        Assert.Equal(5, got.Status);
    }
}