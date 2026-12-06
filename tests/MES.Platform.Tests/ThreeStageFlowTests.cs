using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Devices;
using MES.Platform.Hosting;
using MES.Platform.Line;
using MES.Platform.Stations;
using Microsoft.EntityFrameworkCore;

namespace MES.Platform.Tests;

/// <summary>
/// 三阶段"发送"链路测试：参数入队 SimulatedPlcDevice -> StationLoop 消费 -> StnProcess 执行。
/// 对齐 REST 接口(/api/stations/{stationNo}/load|assemble|unload 入队) 与 MesHostedService(后台消费) 的调度语义。
/// 覆盖：Load 不校验路由、Unload OK/NOK 结果与统计（下一站改为按条码查询，见 LineManager.QueryNextStepAsync）。
/// </summary>
public class ThreeStageFlowTests
{
    private const string L = "FanLine";

    private static MesDbContext NewCtx()
    {
        var o = new DbContextOptionsBuilder<MesDbContext>().UseSqlite("DataSource=:memory:");
        var ctx = new MesDbContext(o.Options);
        ctx.Database.OpenConnection();
        ctx.Database.EnsureCreated();
        return ctx;
    }

    /// <summary>构建产线：工序 OP10/OP20/OP30，工站 Stn10/Stn20/Stn30 依次挂载，机型 BYD-C-A 工艺路线 [OP10,OP20,OP30]。</summary>
    private static LineManager BuildLine()
    {
        var line = new LineManager();
        line.AddLine(L);
        line.AddOp(L, "OP10", "上料", 10);
        line.AddOp(L, "OP20", "组装", 20);
        line.AddOp(L, "OP30", "测试", 30);
        line.AddStation(L, "Stn10");
        line.AddStation(L, "Stn20");
        line.AddStation(L, "Stn30");
        line.AssignStationToOp(L, "Stn10", "OP10");
        line.AssignStationToOp(L, "Stn20", "OP20");
        line.AssignStationToOp(L, "Stn30", "OP30");
        line.AddPartRoute(L, "BYD-C-A", "R1", new[] { "OP10", "OP20", "OP30" });
        return line;
    }

    /// <summary>工站运行时数据：注入统计对象，供 Unload 计数断言。</summary>
    private static StnRunningData Data(string stationNo, StationRuntimeStat stat) =>
        new() { Line = L, StationNo = stationNo, PartNo = "BYD-C-A", Stat = stat };

    /// <summary>发送 Load：入队 -> 消费 -> 返回执行结果码。</summary>
    private static async Task<ResultCode> SendLoadAsync(SimulatedPlcDevice dev, StnRunningData data, IUnitRepository repo, string unitSn)
    {
        dev.EnqueueLoad(new LoadParam { UnitSN = unitSn });
        var code = ResultCode.Ok;
        var loop = new StationLoop(async p => code = await new DefaultStnProcess(data, repo).RunLoadAsync(p));
        await loop.TickAsync(dev);
        return code;
    }

    /// <summary>发送 Unload：入队 -> 消费 -> 返回执行结果码。</summary>
    private static async Task<ResultCode> SendUnloadAsync(SimulatedPlcDevice dev, StnRunningData data, IUnitRepository repo, string unitSn, bool isOk)
    {
        dev.EnqueueUnload(new UnloadParam { UnitSN = unitSn, IsOk = isOk });
        var code = ResultCode.Ok;
        var loop = new StationLoop(
            _ => Task.CompletedTask,
            _ => Task.CompletedTask,
            async p => code = await new DefaultStnProcess(data, repo).RunUnloadAsync(p));
        await loop.TickAsync(dev);
        return code;
    }

    // ---- 测试用例 ----

    [Fact]
    public async Task SendLoad_AnyUnit_Ok_Even_Without_Route()
    {
        // Load 只做上料登记，不校验该条码是否属于任何工艺路线/机型
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var stat = new StationRuntimeStat();
        var dev = new SimulatedPlcDevice();

        var code = await SendLoadAsync(dev, Data("Stn10", stat), repo, "X-NO-ROUTE-999");

        Assert.Equal(ResultCode.Ok, code);
        var u = await repo.GetByUnitSnAsync("X-NO-ROUTE-999");
        Assert.NotNull(u);
        Assert.Equal("Stn10", u!.CurrentOp);
    }

    [Fact]
    public async Task SendUnload_Ok_Returns_Ok_And_Counts()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var stat = new StationRuntimeStat();
        var dev = new SimulatedPlcDevice();

        var code = await SendUnloadAsync(dev, Data("Stn10", stat), repo, "BYD-0001", true);

        Assert.Equal(ResultCode.Ok, code);
        Assert.Equal(1, stat.OkCount);
        Assert.Equal(0, stat.NokCount);
        Assert.Equal("BYD-0001", stat.LastUnloadUnit);
    }

    [Fact]
    public async Task SendUnload_Nok_Returns_UserDef150_And_Counts()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var stat = new StationRuntimeStat();
        var dev = new SimulatedPlcDevice();

        var code = await SendUnloadAsync(dev, Data("Stn10", stat), repo, "BYD-0002", false);

        Assert.Equal(ResultCode.UserDef150, code);
        Assert.Equal(0, stat.OkCount);
        Assert.Equal(1, stat.NokCount);
    }

    // ---- 上料路由校验（/load 接口层异步拒绝，底层判定在 LineManager.CanLoadAtStation）----

    /// <summary>异步校验：调用有状态 CanLoadAtStation（需 IUnitRepository 查询条码进度）。</summary>
    private static Task<(bool Ok, string? Error)> CanLoadAsync(LineManager line, IUnitRepository repo, string stationNo, string partNo, string unitSn)
        => line.CanLoadAtStation(L, stationNo, partNo, unitSn, repo);

    [Fact]
    public async Task CanLoad_NewUnit_Accepts_Only_At_First_Op()
    {
        // 新条码只能在路线首工序 OP10(Stn10) 上料
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var line = BuildLine();

        var r10 = await CanLoadAsync(line, repo, "Stn10", "BYD-C-A", "SN-0001");
        Assert.True(r10.Ok);
        Assert.Null(r10.Error);

        // 同一条码在非首工序 Stn20(OP20) 上料应被拒绝
        var r20 = await CanLoadAsync(line, repo, "Stn20", "BYD-C-A", "SN-0001");
        Assert.False(r20.Ok);
        Assert.Contains("首工序", r20.Error);
    }

    [Fact]
    public async Task CanLoad_Rejects_When_PartNo_Not_Configured()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var line = BuildLine();

        var r = await CanLoadAsync(line, repo, "Stn10", "OTHER-M", "SN-0002");
        Assert.False(r.Ok);
        Assert.Contains("未配置", r.Error);
    }

    [Fact]
    public async Task CanLoad_Rejects_When_Station_Not_Mounted_To_Op()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var line = BuildLine();
        line.AddStation(L, "Stn99");

        var r = await CanLoadAsync(line, repo, "Stn99", "BYD-C-A", "SN-0003");
        Assert.False(r.Ok);
        Assert.Contains("未挂载工序", r.Error);
    }

    [Fact]
    public async Task CanLoad_Rejects_When_StationOp_Not_In_PartRoute()
    {
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        var line = BuildLine();
        line.AddStation(L, "Stn40");
        line.AssignStationToOp(L, "Stn40", "OP40");

        var r = await CanLoadAsync(line, repo, "Stn40", "BYD-C-A", "SN-0004");
        Assert.False(r.Ok);
        Assert.Contains("不包含", r.Error);
    }

    [Fact]
    public async Task CanLoad_Rejects_When_Unit_Already_In_Line()
    {
        // 条码已在产线中（CurrentOp 非空，上料未下料）：不得重复上料
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        await repo.SaveUnitAsync(new WipUnit { UnitSN = "SN-INLINE", PartNo = "BYD-C-A", CurrentOp = "Stn10" });
        var line = BuildLine();

        var r = await CanLoadAsync(line, repo, "Stn10", "BYD-C-A", "SN-INLINE");
        Assert.False(r.Ok);
        Assert.Contains("已在产线", r.Error);
    }

    [Fact]
    public async Task CanLoad_After_UnloadOk_Accepts_Only_Next_Op()
    {
        // 首工序 Unload OK（LastUnloadOp=OP10）后：只能在路线下一工序 OP20(Stn20) 上料
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        await repo.SaveUnitAsync(new WipUnit { UnitSN = "SN-STEP", PartNo = "BYD-C-A", LastUnloadOp = "OP10" });
        var line = BuildLine();

        var rOk = await CanLoadAsync(line, repo, "Stn20", "BYD-C-A", "SN-STEP");
        Assert.True(rOk.Ok);
        Assert.Null(rOk.Error);

        // 回到首工序 Stn10(OP10) 上料应被拒绝
        var rPrev = await CanLoadAsync(line, repo, "Stn10", "BYD-C-A", "SN-STEP");
        Assert.False(rPrev.Ok);
        Assert.Contains("下一工序", rPrev.Error);

        // 越级到末工序 Stn30(OP30) 上料应被拒绝
        var rSkip = await CanLoadAsync(line, repo, "Stn30", "BYD-C-A", "SN-STEP");
        Assert.False(rSkip.Ok);
        Assert.Contains("下一工序", rSkip.Error);
    }

    [Fact]
    public async Task CanLoad_Rejects_When_Unit_Finished_Last_Op()
    {
        // 已完成末工序（LastUnloadOp=OP30）：无下一工序可上料
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        await repo.SaveUnitAsync(new WipUnit { UnitSN = "SN-DONE", PartNo = "BYD-C-A", LastUnloadOp = "OP30" });
        var line = BuildLine();

        var r = await CanLoadAsync(line, repo, "Stn30", "BYD-C-A", "SN-DONE");
        Assert.False(r.Ok);
        Assert.Contains("无下一工序", r.Error);
    }

    [Fact]
    public async Task CanLoad_Rejects_When_Unit_PartNo_Mismatch()
    {
        // 条码已按机型 A 流转，不能以机型 B 上料（B 也须有工艺路线，否则先命中"未配置"）
        await using var ctx = NewCtx();
        var repo = new EfUnitRepository(ctx);
        await repo.SaveUnitAsync(new WipUnit { UnitSN = "SN-OTHER", PartNo = "BYD-C-A", LastUnloadOp = "OP10" });
        var line = BuildLine();
        line.AddPartRoute(L, "BYD-C-B", "R2", new[] { "OP10", "OP20", "OP30" });

        var r = await CanLoadAsync(line, repo, "Stn20", "BYD-C-B", "SN-OTHER");
        Assert.False(r.Ok);
        Assert.Contains("不能以机型", r.Error);
    }
}
