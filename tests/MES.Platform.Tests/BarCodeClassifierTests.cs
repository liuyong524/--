using MES.Platform.Data;
using Microsoft.EntityFrameworkCore;

namespace MES.Platform.Tests;

/// <summary>
/// 条码自动识别测试：主码、托盘码、零件码分类与托盘绑定解析。
/// </summary>
public class BarCodeClassifierTests
{
    private const string L = "LineA";
    private const string P = "FAN-A";

    private static MesDbContext NewCtx()
    {
        var o = new DbContextOptionsBuilder<MesDbContext>().UseSqlite("DataSource=:memory:");
        var ctx = new MesDbContext(o.Options);
        ctx.Database.OpenConnection();
        ctx.Database.EnsureCreated();
        return ctx;
    }

    private static async Task SeedCodesAsync(MesDbContext ctx)
    {
        ctx.PartCodeCfgs.AddRange(
            new PartCodeCfg
            {
                Line = L, PartNo = P, CodeType = PartCodeTypes.Main,
                Name = "产品主码", Pattern = @"^MAIN\d{6}$", Required = true, Sequence = 0
            },
            new PartCodeCfg
            {
                Line = L, PartNo = P, CodeType = PartCodeTypes.Pallet,
                Name = "托盘码", Pattern = @"^PL\d{6}$", Required = false, Sequence = 1
            },
            new PartCodeCfg
            {
                Line = L, PartNo = P, CodeType = PartCodeTypes.Part,
                Name = "转子轴", Pattern = @"^RS\d{6}$", Required = true, Sequence = 2
            });
        await ctx.SaveChangesAsync();
    }

    private static BarCodeClassifier Build(MesDbContext ctx)
        => new(new PartCodeService(ctx), new EfPalletRepository(ctx));

    [Fact]
    public async Task Classify_Main_Pallet_Part()
    {
        await using var ctx = NewCtx();
        await SeedCodesAsync(ctx);

        var plan = await Build(ctx).ClassifyAsync(L, P, "MAIN000001", "PL000001", new[] { "RS000001" });

        Assert.True(plan.Ok);
        Assert.Equal("MAIN000001", plan.MainSN);
        Assert.Equal("PL000001", plan.PalletSN);
        Assert.Single(plan.Parts);
        Assert.Equal("转子轴", plan.Parts[0].PartName);
        Assert.Contains("RS000001", plan.ComponentCodes);
    }

    [Fact]
    public async Task Classify_PalletOnly_Uses_Binding()
    {
        await using var ctx = NewCtx();
        await SeedCodesAsync(ctx);
        ctx.PalletBindings.Add(new PalletBinding
        {
            LineNo = L, PalletNo = "PL000001", SN3 = "MAIN000001", CreatedAt = DateTime.Now
        });
        await ctx.SaveChangesAsync();

        var plan = await Build(ctx).ClassifyAsync(L, P, "PL000001", null, null);

        Assert.True(plan.Ok);
        Assert.Equal("MAIN000001", plan.MainSN);
        Assert.Equal("PL000001", plan.PalletSN);
    }

    [Fact]
    public async Task Classify_PalletOnly_Unbound_Fails()
    {
        await using var ctx = NewCtx();
        await SeedCodesAsync(ctx);

        var plan = await Build(ctx).ClassifyAsync(L, P, "PL000001", null, null);

        Assert.False(plan.Ok);
        Assert.Contains("尚未绑定", plan.Error);
    }

    [Fact]
    public async Task Classify_Ambiguous_Pattern_Fails()
    {
        await using var ctx = NewCtx();
        ctx.PartCodeCfgs.AddRange(
            new PartCodeCfg
            {
                Line = L, PartNo = P, CodeType = PartCodeTypes.Main,
                Name = "产品主码", Pattern = @"^MAIN\d{6}$", Required = true, Sequence = 0
            },
            new PartCodeCfg
            {
                Line = L, PartNo = P, CodeType = PartCodeTypes.Pallet,
                Name = "托盘码", Pattern = @"^MAIN", Required = false, Sequence = 1
            });
        await ctx.SaveChangesAsync();

        var plan = await Build(ctx).ClassifyAsync(L, P, "MAIN000001", null, null);

        Assert.False(plan.Ok);
        Assert.Contains("同时命中", plan.Error);
    }

    [Fact]
    public async Task Classify_NoDefinitions_Falls_Back()
    {
        await using var ctx = NewCtx();

        var plan = await Build(ctx).ClassifyAsync(L, P, "UNIT-1", "PALLET-1", new[] { "PART-1" });

        Assert.True(plan.Ok);
        Assert.False(plan.UsedDefinitions);
        Assert.Equal("UNIT-1", plan.MainSN);
        Assert.Equal("PALLET-1", plan.PalletSN);
        Assert.Single(plan.Parts);
        Assert.Equal("PART-1", plan.Parts[0].Code);
    }
}
