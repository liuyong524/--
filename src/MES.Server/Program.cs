using MES.Platform.Abstractions;
using MES.Platform.Contracts;
using MES.Platform.Data;
using MES.Platform.Line;
using MES.Platform.Scripts;
using MES.Platform.Stations;
using MES.Server;
using MES.Server.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var connStr = builder.Configuration.GetConnectionString("Default");
builder.Services.AddDbContext<MesDbContext>(o =>
{
    if (string.IsNullOrEmpty(connStr)) o.UseSqlite("Data Source=mes-server.db");
    else o.UseSqlServer(connStr);
});
builder.Services.AddScoped<IUnitRepository, EfUnitRepository>();
builder.Services.AddScoped<IPalletRepository, EfPalletRepository>();
builder.Services.AddScoped<PartCodeService>();
builder.Services.AddScoped<BarCodeClassifier>();
builder.Services.AddSingleton<IStnLogger, StnLogger>();
builder.Services.AddSingleton<IReportService>(DefaultReportService.Instance);
builder.Services.AddSingleton<StationDeviceHost>();
builder.Services.AddSingleton<LineManager>();
builder.Services.AddSingleton<MesRunState>();
builder.Services.AddSingleton<ScriptLoader>();
builder.Services.AddHostedService<MesHostedService>();

// CORS：允许 Monitor/Config 两个桌面端内置 WebView2 的 origin 调用
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

// SignalR：实时推送执行结果与工站状态变化
builder.Services.AddSignalR();

var app = builder.Build();
app.UseCors();

// 健康检查：桌面端探测 server 是否在线
app.MapGet("/api/health", () => Results.Ok(new { status = "up", time = DateTime.Now }));

MapStationTriggerApi(app);
MapConfigApi(app);
MapReadonlyApi(app);
RoutingApi.MapRoutingApi(app);
PartCodeApi.MapPartCodeApi(app);
ScriptApi.MapScriptApi(app);
MapMonitorApi(app);
AccCommApi.MapAccCommApi(app); // ACCComm 预定义命令接口：POST /api/comm/{command}

app.MapHub<MesHub>("/hubs/mes");

app.Run();

/// <summary>
/// 工站触发 REST API：Load / Assemble / Unload 由外部（Monitor 桌面端 / 后续真实 PLC 网关）调用。
/// 装配(Assemble)为独立可选步骤，运行于 Load 之后、Unload 之前。采用"入队异步"：接口仅把参数写入对应工站的
/// 模拟 PLC 队列，由后台 MES 自动循环消费执行，与现有 PLC 队列同构，避免并发与作用域问题。
/// NextStep 为"任何时间按条码查询下一站/机型"的独立只读查询，见 RoutingApi 的 GET /api/nextstep。
/// </summary>
static void MapStationTriggerApi(WebApplication app)
{
    var group = app.MapGroup("/api/stations/{stationNo}").WithTags("StationTrigger");

    group.MapPost("/load", async (string stationNo, LoadTrigger body, StationDeviceHost devices, LineManager line,
        IUnitRepository repo, BarCodeClassifier classifier) =>
    {
        if (string.IsNullOrWhiteSpace(body.UnitSN)) return Results.BadRequest(new { message = "unitSN 不能为空。" });

        // 上料不要求调用方区分主码/托盘码：按机型码定义自动识别所有扫描码
        var partNo = body.PartNo ?? devices.Stat(stationNo).PartNo;
        var lineName = line.FindLineOfStation(stationNo);
        var plan = await classifier.ClassifyAsync(lineName ?? "", partNo, body.UnitSN, body.PalletSN, body.ComponentSN);
        if (!plan.Ok)
            return Results.BadRequest(new { message = $"上料校验失败：{plan.Error}" });

        // 基础重复上料校验：不依赖机型/工艺路线是否配置，只要主码仍在工站中就必须拒绝
        var loaded = await repo.GetByUnitSnAsync(plan.MainSN);
        if (loaded is not null && !string.IsNullOrEmpty(loaded.CurrentOp))
            return Results.BadRequest(new { message = $"上料校验失败：条码 {plan.MainSN} 已在工站 {loaded.CurrentOp} 中，不能重复上料。" });

        // 上料路由校验使用识别后的产品主码
        if (!string.IsNullOrEmpty(partNo) && lineName != null)
        {
            var check = await line.CanLoadAtStation(lineName, stationNo, partNo, plan.MainSN, repo);
            if (!check.Ok)
                return Results.BadRequest(new { message = $"上料校验失败：{check.Error}" });
        }

        // Load 只校验，不写入托盘/零件绑定；绑定由 Unload 脚本完成
        devices.GetOrAdd(stationNo).EnqueueLoad(new LoadParam
        {
            UnitSN = plan.MainSN,
            ScannedSN = body.UnitSN,
            CodeType = plan.MainSN == body.UnitSN ? PartCodeTypes.Main : PartCodeTypes.Pallet,
            PartNo = partNo,
            PartTypeID = body.PartTypeID ?? "FAN",
            PalletSN = plan.PalletSN,
            ComponentSN = plan.ComponentCodes.ToList(),
            Plan = plan,
            IsPreResolved = plan.UsedDefinitions
        });
        return Results.Accepted($"/api/stations/{stationNo}/load", new { stationNo, stage = "load", message = $"已将条码 {plan.MainSN} 触发 Load（入队异步执行，机型 {partNo}，主码 {plan.MainSN}，托盘码 {(string.IsNullOrEmpty(plan.PalletSN) ? "-" : plan.PalletSN)}）。" });
    });

    group.MapPost("/assemble", async (string stationNo, AssembleTrigger body, StationDeviceHost devices,
        LineManager line, IUnitRepository repo, PartCodeService codes) =>
    {
        if (string.IsNullOrWhiteSpace(body.UnitSN)) return Results.BadRequest(new { message = "unitSN 不能为空。" });

        // 装配时机校验：主码须已在本工站上料（Load 之后）、尚未下料（Unload 之前），复用下料的"已上料"状态校验。
        var lineName = line.FindLineOfStation(stationNo);
        if (lineName != null)
        {
            var check = await line.CanUnloadAtStation(lineName, stationNo, body.UnitSN, repo);
            if (!check.Ok)
                return Results.BadRequest(new { message = $"装配校验失败：{check.Error}" });
        }

        // 零件码校验：条码须匹配托盘码或零件码规则；必填零件码必须在本次装配中出现
        var partNo = devices.Stat(stationNo).PartNo;
        if (string.IsNullOrEmpty(partNo))
        {
            var unit = await repo.GetByUnitSnAsync(body.UnitSN);
            partNo = unit?.PartNo ?? "";
        }
        var codeCheck = await codes.ValidateComponentsAsync(lineName ?? "", partNo, body.ComponentSN, true);
        if (!codeCheck.Ok)
            return Results.BadRequest(new { message = $"装配校验失败：{codeCheck.Error}" });

        devices.GetOrAdd(stationNo).EnqueueAssemble(new AssembleParam { UnitSN = body.UnitSN, ComponentSN = body.ComponentSN ?? new() });
        return Results.Accepted($"/api/stations/{stationNo}/assemble", new { stationNo, stage = "assemble", message = $"已触发条码 {body.UnitSN} 的装配（入队异步执行，零件码 {body.ComponentSN?.Count ?? 0} 个）。" });
    });

    group.MapPost("/unload", async (string stationNo, UnloadTrigger body, StationDeviceHost devices,
        LineManager line, IUnitRepository repo, BarCodeClassifier classifier) =>
    {
        if (string.IsNullOrWhiteSpace(body.UnitSN)) return Results.BadRequest(new { message = "unitSN 不能为空。" });

        var lineName = line.FindLineOfStation(stationNo);
        var unit = await repo.GetByUnitSnAsync(body.UnitSN);
        var partNo = unit?.PartNo ?? devices.Stat(stationNo).PartNo;

        // 自动识别主码/托盘码/零件码；Unload 只关心识别结果，不在服务端绑定
        var plan = await classifier.ClassifyAsync(lineName ?? "", partNo, body.UnitSN, body.PalletSN, body.ComponentSN);
        if (!plan.Ok)
            return Results.BadRequest(new { message = $"下料校验失败：{plan.Error}" });

        // RequireLoadOk=true 时保持原有在站/已上料校验；false 时允许直接下料
        if (body.RequireLoadOk && lineName != null)
        {
            var check = await line.CanUnloadAtStation(lineName, stationNo, plan.MainSN, repo);
            if (!check.Ok)
                return Results.BadRequest(new { message = $"下料校验失败：{check.Error}" });
        }

        devices.GetOrAdd(stationNo).EnqueueUnload(new UnloadParam
        {
            UnitSN = plan.MainSN,
            IsOk = body.IsOk,
            RequireLoadOk = body.RequireLoadOk,
            PalletSN = plan.PalletSN,
            ComponentSN = plan.ComponentCodes.ToList(),
            Plan = plan,
            IsPreResolved = plan.UsedDefinitions
        });
        return Results.Accepted($"/api/stations/{stationNo}/unload", new { stationNo, stage = "unload", message = $"已触发条码 {plan.MainSN} 的 Unload（入队异步执行，要求 Load OK={body.RequireLoadOk}）。" });
    });
}

/// <summary>产线/工站配置与工站启停 REST API；启停成功经 SignalR 推送状态变化。
/// 产线/工站均落库（acc_line_cfg / acc_line_stn_cfg），重启后由 MesHostedService 恢复。</summary>
static void MapConfigApi(WebApplication app)
{
    // 产线配置：落库 + 内存
    app.MapPost("/api/lines", (LineCreateBody body, LineManager line, MesDbContext ctx) =>
    {
        if (string.IsNullOrWhiteSpace(body.Line)) return Results.BadRequest(new { message = "line 不能为空。" });
        if (ctx.LineCfgs.All(x => x.Line != body.Line))
        {
            ctx.LineCfgs.Add(new LineCfgEntity { Line = body.Line });
            ctx.SaveChanges();
        }
        line.AddLine(body.Line);
        return Results.Ok(new { line = body.Line });
    }).WithTags("Config");

    app.MapGet("/api/lines", (LineManager line) => line.GetLines()).WithTags("Config");

    app.MapGet("/api/lines/{lineName}", (string lineName, LineManager line) =>
    {
        var stations = line.GetStations(lineName).Select(ToStationDto);
        return Results.Ok(new LineDto(lineName, stations));
    }).WithTags("Config");

    // 工站配置：scriptTypeFullName 为空→默认 DefaultStnProcess；否则须在运行时扫描结果中匹配。
    // 落库（acc_line_stn_cfg）+ 内存。op 可选：定义工站时可直接关联已存在的工序（同时落库 StationOpCfgs）。
    app.MapPost("/api/lines/{lineName}/stations", (string lineName, StationCreateBody body, LineManager line, ScriptLoader loader, MesDbContext ctx) =>
    {
        if (string.IsNullOrWhiteSpace(body.StationNo)) return Results.BadRequest(new { message = "stationNo 不能为空。" });
        if (!string.IsNullOrWhiteSpace(body.Op) && !line.GetOps(lineName).Any(o => o.Op == body.Op))
            return Results.BadRequest(new { message = $"工序 {body.Op} 不存在，请先在工序配置中定义。" });
        Type? type = null;
        if (!string.IsNullOrWhiteSpace(body.ScriptTypeFullName))
        {
            var plugins = loader.ScanForStnTypes(PluginsDir());
            type = plugins.FirstOrDefault(p => p.FullName == body.ScriptTypeFullName);
            if (type is null) return Results.NotFound(new { message = $"未找到脚本类型 {body.ScriptTypeFullName}。" });
        }
        var cfg = ctx.StationCfgs.FirstOrDefault(x => x.Line == lineName && x.StationNo == body.StationNo);
        if (cfg is null)
        {
            ctx.StationCfgs.Add(new StationCfgEntity
            {
                Line = lineName,
                StationNo = body.StationNo,
                ScriptTypeFullName = body.ScriptTypeFullName ?? "",
                Running = true
            });
        }
        else
        {
            cfg.ScriptTypeFullName = body.ScriptTypeFullName ?? "";
        }

        // 定义工站时可直接关联工序（工序须已存在）；工序挂载同时落库 StationOpCfgs
        if (!string.IsNullOrWhiteSpace(body.Op))
        {
            var sop = ctx.StationOpCfgs.FirstOrDefault(x => x.Line == lineName && x.StationNo == body.StationNo);
            if (sop is null) ctx.StationOpCfgs.Add(new StationOpCfg { Line = lineName, StationNo = body.StationNo, Op = body.Op });
            else sop.Op = body.Op;
        }
        ctx.SaveChanges();
        line.AddStation(lineName, body.StationNo, type);
        if (!string.IsNullOrWhiteSpace(body.Op)) line.AssignStationToOp(lineName, body.StationNo, body.Op);
        return Results.Ok(ToStationDto(line.GetStations(lineName).Single(s => s.StationNo == body.StationNo)));
    }).WithTags("Config");

    // 插件脚本类型清单（供配置界面下拉）
    app.MapGet("/api/plugins/types", (ScriptLoader loader) =>
        loader.ScanForStnTypes(PluginsDir()).Select(t => new PluginTypeDto(t.Name, t.FullName!))).WithTags("Config");

    // 工站启停：仅切换运行状态，保留配置，并把 Running 落库以便重启恢复
    static void SetRunningAndPush(string lineName, string stationNo, bool running, LineManager line, IHubContext<MesHub, IMesHub> hub, MesDbContext ctx)
    {
        if (!line.GetStations(lineName).Any(s => s.StationNo == stationNo))
        {
            return;
        }
        line.SetRunning(lineName, stationNo, running);
        var cfg = ctx.StationCfgs.FirstOrDefault(x => x.Line == lineName && x.StationNo == stationNo);
        if (cfg is null)
        {
            ctx.StationCfgs.Add(new StationCfgEntity { Line = lineName, StationNo = stationNo, Running = running });
        }
        else
        {
            cfg.Running = running;
        }
        ctx.SaveChanges();
        var station = line.GetStations(lineName).Single(s => s.StationNo == stationNo);
        var dto = ToStationDto(station);
        _ = hub.Clients.All.StationStateChanged(dto);
    }

    app.MapPost("/api/lines/{lineName}/stations/{stationNo}/start", (string lineName, string stationNo, LineManager line, IHubContext<MesHub, IMesHub> hub, MesDbContext ctx) =>
    {
        if (!line.GetStations(lineName).Any(s => s.StationNo == stationNo)) return Results.NotFound(new { message = "工站不存在。" });
        SetRunningAndPush(lineName, stationNo, true, line, hub, ctx);
        return Results.Ok(new { line = lineName, stationNo, running = true });
    }).WithTags("Config");

    app.MapPost("/api/lines/{lineName}/stations/{stationNo}/stop", (string lineName, string stationNo, LineManager line, IHubContext<MesHub, IMesHub> hub, MesDbContext ctx) =>
    {
        if (!line.GetStations(lineName).Any(s => s.StationNo == stationNo)) return Results.NotFound(new { message = "工站不存在。" });
        SetRunningAndPush(lineName, stationNo, false, line, hub, ctx);
        return Results.Ok(new { line = lineName, stationNo, running = false });
    }).WithTags("Config");

    // 产线一键启停：遍历产线全部工站切换运行状态并落库推送（Monitor 页产线启动/停止）
    app.MapPost("/api/lines/{lineName}/start", (string lineName, LineManager line, IHubContext<MesHub, IMesHub> hub, MesDbContext ctx) =>
    {
        var stations = line.GetStations(lineName).ToList();
        if (stations.Count == 0) return Results.NotFound(new { message = "产线不存在或无工站。" });
        foreach (var s in stations) SetRunningAndPush(lineName, s.StationNo, true, line, hub, ctx);
        return Results.Ok(new { line = lineName, running = true });
    }).WithTags("Config");

    app.MapPost("/api/lines/{lineName}/stop", (string lineName, LineManager line, IHubContext<MesHub, IMesHub> hub, MesDbContext ctx) =>
    {
        var stations = line.GetStations(lineName).ToList();
        if (stations.Count == 0) return Results.NotFound(new { message = "产线不存在或无工站。" });
        foreach (var s in stations) SetRunningAndPush(lineName, s.StationNo, false, line, hub, ctx);
        return Results.Ok(new { line = lineName, running = false });
    }).WithTags("Config");

    // 产线级换型：为该产线所有工站统一设置当前机型（机型须已配置工艺路线）
    app.MapPost("/api/lines/{lineName}/partno", (string lineName, PartNoBody body, LineManager line, StationDeviceHost devices) =>
    {
        if (string.IsNullOrWhiteSpace(body.PartNo)) return Results.BadRequest(new { message = "partNo 不能为空。" });
        if (!line.GetPartRoutes(lineName).Any(p => p.PartNo == body.PartNo))
            return Results.NotFound(new { message = $"机型 {body.PartNo} 未配置工艺路线。" });
        var stations = line.GetStations(lineName).ToList();
        if (stations.Count == 0) return Results.NotFound(new { message = "产线不存在或无工站。" });
        foreach (var s in stations) devices.Stat(s.StationNo).PartNo = body.PartNo;
        return Results.Ok(new { line = lineName, partNo = body.PartNo });
    }).WithTags("Config");
}

/// <summary>只读状态查询 REST API。</summary>
static void MapReadonlyApi(WebApplication app)
{
    // 运行中工站
    app.MapGet("/api/running", (LineManager line) => line.GetRunningAll().Select(ToStationDto)).WithTags("Readonly");

    // 最近执行结果（内存，最多 50 条）
    app.MapGet("/api/runrecords", (MesRunState runState) =>
        runState.GetRecent(50).Select(r => new RunRecordDto(r.UnitSN, r.StationNo, r.Result, r.Saved, r.At))).WithTags("Readonly");

    // 最近落库 WIP 数据
    app.MapGet("/api/wip/recent", async (IUnitRepository repo, int take = 10) =>
        await repo.GetRecentUnitsAsync(take)).WithTags("Readonly");
    // 托盘绑定管理 API（对齐原 ACC PalletHelper）
    app.MapPost("/api/pallets/bind", async (PalletBindBody body, IPalletRepository pallet,
        IUnitRepository repo, PartCodeService codes) =>
    {
        if (string.IsNullOrWhiteSpace(body.LineNo) || string.IsNullOrWhiteSpace(body.PalletNo) || string.IsNullOrWhiteSpace(body.SN3))
            return Results.BadRequest(new { message = "lineNo/palletNo/sn3 均不能为空。" });

        // 托盘码/产品主码校验：按主条码已登记的机型匹配规则，未登记机型的条码不做拦截
        var unit = await repo.GetByUnitSnAsync(body.SN3);
        var partNo = unit?.PartNo ?? "";
        var mainCheck = await codes.ValidateMainAsync(body.LineNo, partNo, body.SN3);
        if (!mainCheck.Ok)
            return Results.BadRequest(new { message = $"托盘绑定失败：{mainCheck.Error}" });
        var palletCheck = await codes.ValidatePalletAsync(body.LineNo, partNo, body.PalletNo);
        if (!palletCheck.Ok)
            return Results.BadRequest(new { message = $"托盘绑定失败：{palletCheck.Error}" });

        await pallet.BindPalletAsync(body.LineNo, body.PalletNo, body.SN3);
        return Results.Ok(new { message = "托盘绑定成功。" });
    }).WithTags("Readonly");

    app.MapGet("/api/pallets/{lineNo}/{palletNo}", async (string lineNo, string palletNo, IPalletRepository pallet) =>
    {
        var sn = await pallet.GetUnitSnAsync(lineNo, palletNo);
        return string.IsNullOrEmpty(sn)
            ? Results.NotFound(new { message = "未找到该托盘的绑定。" })
            : Results.Ok(new { lineNo, palletNo, sn3 = sn });
    }).WithTags("Readonly");

    app.MapDelete("/api/pallets/{lineNo}/{palletNo}", async (string lineNo, string palletNo, IPalletRepository pallet) =>
    {
        var ok = await pallet.UnbindAsync(lineNo, palletNo);
        return ok
            ? Results.Ok(new { message = "托盘解绑成功。" })
            : Results.NotFound(new { message = "未找到该托盘的绑定。" });
    }).WithTags("Readonly");

    // 站点事件日志（对齐原 ACC StnEventLog，内存最近 200 条；可按 station 过滤工站、按 level 过滤 Success/Warning/Error）
    app.MapGet("/api/stations/logs", (IStnLogger logger, int take = 50, string? level = null, string? station = null) =>
    {
        // 先取内存全部日志（200 条，与 StnLogger.Max 一致）再过滤，避免按工站过滤时被"先截断后过滤"丢弃目标工站记录
        var logs = logger.GetRecent(200).Select(ToMonitorLogDto);
        if (!string.IsNullOrWhiteSpace(station))
            logs = logs.Where(x => x.StationNo == station).ToList();
        if (!string.IsNullOrWhiteSpace(level) && Enum.TryParse<StnLogLevel>(level, true, out var lv))
            logs = logs.Where(x => x.Level == lv.ToString()).ToList();
        return logs.Take(take);
    }).WithTags("Readonly");
}

/// <summary>Monitor 只读 REST API：产线监控页/工站详情页（对齐原 ACC PGLine/PGStation）。</summary>
static void MapMonitorApi(WebApplication app)
{
    // 产线监控页（PGLine）：工站列表 + 运行机型 + 在产单元 + 站点事件日志
    app.MapGet("/api/monitor/lines/{line}", async (string line, LineManager lineMgr, StationDeviceHost devices, IUnitRepository repo, IStnLogger logger, int take = 50) =>
    {
        var stations = lineMgr.GetStations(line).ToList();
        var stationNos = stations.Select(s => s.StationNo).ToList();
        // 在产单元（数据库 WipUnits，CurrentOp 非空 = 在产中）
        var units = (await repo.GetUnitsByOpsAsync(stationNos, take)).ToList();
        // 当前 WIP 以数据库在产条码为准（按工站号分组），替代内存统计，避免服务重启后恒为 0
        var byStation = units.ToLookup(u => u.CurrentOp, u => u.UnitSN);
        var stationDtos = stations
            .Select(s => ToMonitorStationDto(s, devices.Stat(s.StationNo), byStation[s.StationNo]))
            .ToList();
        var runningPartNos = stationDtos
            .Where(s => s.Running && !string.IsNullOrEmpty(s.PartNo))
            .Select(s => s.PartNo)
            .Distinct();
        var logs = logger.GetRecent(take).Select(ToMonitorLogDto);
        // 机型选择数据：可选机型列表（已配置工艺路线的机型）+ 当前机型（取首个非空工站机型）
        var partNos = lineMgr.GetPartRoutes(line).Select(p => p.PartNo).Distinct().ToList();
        var currentPartNo = stationDtos.Select(s => s.PartNo).FirstOrDefault(p => !string.IsNullOrEmpty(p)) ?? "";
        return Results.Ok(new MonitorLineDto(line, stationDtos, runningPartNos, units.Select(ToMonitorUnitDto), logs, partNos, currentPartNo));
    }).WithTags("Monitor");

    // 工站详情页（PGStation）
    app.MapGet("/api/monitor/stations/{line}/{stationNo}", async (string line, string stationNo, LineManager lineMgr, StationDeviceHost devices, IUnitRepository repo, int take = 50) =>
    {
        var s = lineMgr.GetStations(line).FirstOrDefault(x => x.StationNo == stationNo);
        if (s is null) return Results.NotFound(new { message = "工站不存在。" });
        var stat = devices.Stat(stationNo);
        var units = (await repo.GetUnitsByOpsAsync(new[] { stationNo }, take)).ToList();
        var curr = units.Where(u => u.CurrentOp == stationNo).Select(u => u.UnitSN);
        return Results.Ok(new MonitorStationDetailDto(line, stationNo, s.Op, stat.PartNo, s.Running,
            s.ScriptType.Name, stat.OkCount, stat.NokCount, stat.LastLoadUnit, stat.LastUnloadUnit,
            curr, stat.WipUnits, units.Select(ToMonitorUnitDto)));
    }).WithTags("Monitor");
}

static MonitorUnitDto ToMonitorUnitDto(WipUnit u) => new(u.UnitSN, u.PartNo, u.CurrentOp, u.Status, u.LastLoadTime, u.LastUnloadTime);

static MonitorLogDto ToMonitorLogDto(StnLogRecord r) => new(r.StationNo, r.UnitSN, r.Level.ToString(), r.Message, r.At);

static MonitorStationDto ToMonitorStationDto(StationRuntime s, StationRuntimeStat stat, IEnumerable<string>? currUnits = null) => new(
    s.Line, s.StationNo, s.Op, s.ScriptType.Name, s.Running, stat.PartNo, stat.OkCount, stat.NokCount,
    stat.LastLoadUnit, stat.LastUnloadUnit, currUnits ?? stat.CurrUnits, stat.WipUnits);

// ---- 辅助 ----
static string PluginsDir() => Path.Combine(AppContext.BaseDirectory, "plugins");

static StationDto ToStationDto(StationRuntime s) => new(s.Line, s.StationNo, s.ScriptType.Name, s.Running);

// ---- 请求模型 ----
public record LoadTrigger(string UnitSN, string? PartNo = null, string? PartTypeID = null,
    string? PalletSN = null, List<string>? ComponentSN = null);
public record AssembleTrigger(string UnitSN, List<string>? ComponentSN = null);
public record UnloadTrigger(string UnitSN, bool IsOk, bool RequireLoadOk = true,
    string? PalletSN = null, List<string>? ComponentSN = null);
public record PalletBindBody(string LineNo, string PalletNo, string SN3);
public record LineCreateBody(string Line);
/// <summary>产线换型请求：partNo 须已配置工艺路线。</summary>
public record PartNoBody(string PartNo);
/// <summary>工站创建请求：op 可选，定义工站时可直接关联已存在的工序（同时落库 StationOpCfgs）。</summary>
public record StationCreateBody(string StationNo, string? ScriptTypeFullName = null, string? Op = null);
