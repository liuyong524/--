using MES.Platform.Contracts;
using MES.Platform.Data;
using MES.Platform.Line;
using Microsoft.EntityFrameworkCore;

namespace MES.Server;

/// <summary>
/// 工艺路由配置 REST API：工序 / 工站挂载 / 机型路由 / 工艺路线(定义+步骤) / 线体段 CRUD，
/// 每次变更同时落库(MesDbContext)并重灌 LineManager 内存（对齐原 ACC 路由表 acc_*）。
/// </summary>
public static class RoutingApi
{
    public static void MapRoutingApi(WebApplication app)
    {
        var group = app.MapGroup("/api/routing").WithTags("Routing");

        // ---- 概览：某产线的全部路由配置 ----
        group.MapGet("/{line}", (string line, LineManager lm) =>
        {
            var stations = lm.GetStations(line).Select(ToStationDto).ToList();
            return Results.Ok(new
            {
                line,
                ops = lm.GetOps(line).Select(o => new OpDto(o.Line, o.Op, o.Description, o.Sequence)),
                stations,
                stationOps = lm.GetStations(line).Select(s => new StationOpDto(s.Line, s.StationNo, s.Op, s.ScriptType.Name, s.Running)),
                partRoutes = lm.GetPartRoutes(line).Select(p => new PartRouteDto(p.Line, p.PartNo, p.RouteName, p.Ops)),
                routings = lm.GetRoutings(line).Select(ToRoutingDto),
                segments = lm.GetSegments(line).Select(s => new LineSegmentDto(s.Line, s.SegmentCode, s.SegmentName))
            });
        });

        // ---- 工序(OP) ----
        group.MapPost("/{line}/ops", async (string line, OpBody body, LineManager lm, MesDbContext ctx) =>
        {
            if (string.IsNullOrWhiteSpace(body.Op)) return Results.BadRequest(new { message = "op 不能为空。" });
            var row = await ctx.OpCfgs.FirstOrDefaultAsync(x => x.Line == line && x.Op == body.Op);
            if (row is null)
            {
                ctx.OpCfgs.Add(new OpCfgEntity { Line = line, Op = body.Op, Description = body.Description ?? "", Sequence = body.Sequence });
            }
            else
            {
                row.Description = body.Description ?? "";
                row.Sequence = body.Sequence;
            }
            await ctx.SaveChangesAsync();
            lm.LoadRoutingCfg(ctx);
            return Results.Ok(new { line, op = body.Op });
        });

        group.MapDelete("/{line}/ops/{op}", async (string line, string op, LineManager lm, MesDbContext ctx) =>
        {
            var rows = ctx.OpCfgs.Where(x => x.Line == line && x.Op == op).ToList();
            if (rows.Count == 0) return Results.NotFound(new { message = "工序不存在。" });
            ctx.OpCfgs.RemoveRange(rows);
            await ctx.SaveChangesAsync();
            lm.LoadRoutingCfg(ctx);
            return Results.Ok(new { line, op, deleted = true });
        });

        // ---- 工站挂载工序 ----
        group.MapPost("/{line}/station-op", async (string line, StationOpBody body, LineManager lm, MesDbContext ctx) =>
        {
            if (string.IsNullOrWhiteSpace(body.StationNo) || string.IsNullOrWhiteSpace(body.Op))
                return Results.BadRequest(new { message = "stationNo/op 均不能为空。" });
            if (!lm.GetStations(line).Any(s => s.StationNo == body.StationNo))
                return Results.NotFound(new { message = $"工站 {body.StationNo} 不存在。" });
            var row = await ctx.StationOpCfgs.FirstOrDefaultAsync(x => x.Line == line && x.StationNo == body.StationNo);
            if (row is null) ctx.StationOpCfgs.Add(new StationOpCfg { Line = line, StationNo = body.StationNo, Op = body.Op });
            else row.Op = body.Op;
            await ctx.SaveChangesAsync();
            lm.LoadRoutingCfg(ctx);
            return Results.Ok(new { line, stationNo = body.StationNo, op = body.Op });
        });

        // ---- 机型工艺路线 ----
        group.MapPost("/{line}/part-routes", async (string line, PartRouteBody body, LineManager lm, MesDbContext ctx) =>
        {
            if (string.IsNullOrWhiteSpace(body.PartNo) || string.IsNullOrWhiteSpace(body.RouteName))
                return Results.BadRequest(new { message = "partNo/routeName 均不能为空。" });
            if (lm.GetRouting(line, body.RouteName) is null)
                return Results.NotFound(new { message = $"工艺路线 {body.RouteName} 不存在。" });
            var row = await ctx.PartRouteCfgs.FirstOrDefaultAsync(x => x.Line == line && x.PartNo == body.PartNo);
            if (row is null) ctx.PartRouteCfgs.Add(new PartRouteCfg { Line = line, PartNo = body.PartNo, RouteName = body.RouteName, Status = 1 });
            else row.RouteName = body.RouteName;
            await ctx.SaveChangesAsync();
            lm.LoadRoutingCfg(ctx);
            return Results.Ok(new { line, partNo = body.PartNo, routeName = body.RouteName });
        });

        group.MapDelete("/{line}/part-routes/{partNo}", async (string line, string partNo, LineManager lm, MesDbContext ctx) =>
        {
            var rows = ctx.PartRouteCfgs.Where(x => x.Line == line && x.PartNo == partNo).ToList();
            if (rows.Count == 0) return Results.NotFound(new { message = "机型路线不存在。" });
            ctx.PartRouteCfgs.RemoveRange(rows);
            // 同步清理该机型的码定义，避免遗留孤儿配置
            var codes = ctx.PartCodeCfgs.Where(x => x.Line == line && x.PartNo == partNo).ToList();
            ctx.PartCodeCfgs.RemoveRange(codes);
            await ctx.SaveChangesAsync();
            lm.LoadRoutingCfg(ctx);
            return Results.Ok(new { line, partNo, deleted = true });
        });

        // ---- 工艺路线（定义 + 步骤）----
        group.MapPost("/{line}/routes", async (string line, RoutingBody body, LineManager lm, MesDbContext ctx) =>
        {
            if (string.IsNullOrWhiteSpace(body.RouteName))
                return Results.BadRequest(new { message = "routeName 不能为空。" });
            var rev = string.IsNullOrWhiteSpace(body.Rev) ? "A" : body.Rev;
            var route = await ctx.LineRoutingCfgs.FirstOrDefaultAsync(x => x.Line == line && x.RouteName == body.RouteName && x.Rev == rev);
            if (route is null) ctx.LineRoutingCfgs.Add(new LineRoutingCfg { Line = line, RouteName = body.RouteName, Rev = rev });
            else route.Rev = rev;
            await ctx.SaveChangesAsync();

            // 整条路线步骤全量替换
            var oldSteps = await ctx.RoutingStepCfgs.Where(x => x.Line == line && x.RouteName == body.RouteName && x.Rev == rev).ToListAsync();
            ctx.RoutingStepCfgs.RemoveRange(oldSteps);
            var seq = 0;
            foreach (var s in body.Steps ?? new())
            {
                ctx.RoutingStepCfgs.Add(new RoutingStepCfg
                {
                    Line = line,
                    RouteName = body.RouteName,
                    Rev = rev,
                    Op = s.Op,
                    PreOp = s.PreOp ?? "",
                    PreOpState = "",
                    NextOp = s.NextOp ?? "",
                    Description = s.Description ?? "",
                    Status = s.Status,
                    Enable = s.Enable,
                    SegmentCode = s.SegmentCode ?? ""
                });
                seq++;
            }
            await ctx.SaveChangesAsync();
            lm.LoadRoutingCfg(ctx);
            return Results.Ok(new { line, routeName = body.RouteName, rev, steps = body.Steps?.Count ?? 0 });
        });

        group.MapDelete("/{line}/routes/{routeName}", async (string line, string routeName, LineManager lm, MesDbContext ctx) =>
        {
            var routes = ctx.LineRoutingCfgs.Where(x => x.Line == line && x.RouteName == routeName).ToList();
            var steps = ctx.RoutingStepCfgs.Where(x => x.Line == line && x.RouteName == routeName).ToList();
            var parts = ctx.PartRouteCfgs.Where(x => x.Line == line && x.RouteName == routeName).ToList();
            if (routes.Count == 0) return Results.NotFound(new { message = "工艺路线不存在。" });
            ctx.LineRoutingCfgs.RemoveRange(routes);
            ctx.RoutingStepCfgs.RemoveRange(steps);
            ctx.PartRouteCfgs.RemoveRange(parts);
            // 同步清理受影响机型的码定义
            var partNos = parts.Select(p => p.PartNo).ToList();
            var codes = ctx.PartCodeCfgs.Where(x => x.Line == line && partNos.Contains(x.PartNo)).ToList();
            ctx.PartCodeCfgs.RemoveRange(codes);
            await ctx.SaveChangesAsync();
            lm.LoadRoutingCfg(ctx);
            return Results.Ok(new { line, routeName, deleted = true });
        });

        // ---- 线体段 ----
        group.MapPost("/{line}/segments", async (string line, SegmentBody body, LineManager lm, MesDbContext ctx) =>
        {
            if (string.IsNullOrWhiteSpace(body.SegmentCode))
                return Results.BadRequest(new { message = "segmentCode 不能为空。" });
            var row = await ctx.LineSegmentCfgs.FirstOrDefaultAsync(x => x.Line == line && x.SegmentCode == body.SegmentCode);
            if (row is null) ctx.LineSegmentCfgs.Add(new LineSegmentCfg { Line = line, SegmentCode = body.SegmentCode, SegmentName = body.SegmentName ?? "" });
            else row.SegmentName = body.SegmentName ?? "";
            await ctx.SaveChangesAsync();
            lm.LoadRoutingCfg(ctx);
            return Results.Ok(new { line, segmentCode = body.SegmentCode });
        });

        group.MapDelete("/{line}/segments/{segmentCode}", async (string line, string segmentCode, LineManager lm, MesDbContext ctx) =>
        {
            var rows = ctx.LineSegmentCfgs.Where(x => x.Line == line && x.SegmentCode == segmentCode).ToList();
            if (rows.Count == 0) return Results.NotFound(new { message = "线体段不存在。" });
            ctx.LineSegmentCfgs.RemoveRange(rows);
            await ctx.SaveChangesAsync();
            lm.LoadRoutingCfg(ctx);
            return Results.Ok(new { line, segmentCode, deleted = true });
        });

        // ---- NextStep 查询：当前工站(可选机型)的下一工站 ----
        app.MapGet("/api/nextstep/{line}/{stationNo}", (string line, string stationNo, string? partNo, LineManager lm) =>
        {
            var next = lm.GetNextStation(line, stationNo, partNo);
            return Results.Ok(new { line, stationNo, partNo, nextStationNo = next?.StationNo ?? "" });
        }).WithTags("Routing");

        // ---- NextStep 按条码查询：任何时间查询条码的机型与下一工站（不依赖上/下料状态）----
        app.MapGet("/api/nextstep", async (string unitSN, LineManager lm, IUnitRepository repo) =>
        {
            if (string.IsNullOrWhiteSpace(unitSN)) return Results.BadRequest(new { message = "unitSN 不能为空。" });
            var r = await lm.QueryNextStepAsync(unitSN, repo);
            if (r.PartNo is null) return Results.NotFound(new { message = $"未找到条码 {unitSN} 的在制记录。" });
            return Results.Ok(new { unitSN, partNo = r.PartNo, nextStationNo = r.NextStation ?? "" });
        }).WithTags("Routing");
    }

    private static LineRoutingDto ToRoutingDto(LineRouting r) => new(
        r.Line, r.RouteName, r.Rev,
        r.Steps.Select(s => new RoutingStepDto(s.Op, s.PreOp, s.NextOp, s.Description, s.Status, s.Enable, s.SegmentCode)));

    private static StationDto ToStationDto(StationRuntime s) => new(s.Line, s.StationNo, s.ScriptType.Name, s.Running);

    // ---- 请求模型（嵌套避免与 Program 顶层 record 冲突）----
    public record OpBody(string Op, string? Description, int Sequence);
    public record StationOpBody(string StationNo, string Op);
    public record PartRouteBody(string PartNo, string RouteName);
    public record RoutingStepBody(string Op, string? PreOp, string? NextOp, string? Description, int Status, bool Enable, string? SegmentCode);
    public record RoutingBody(string RouteName, string? Rev, List<RoutingStepBody>? Steps);
    public record SegmentBody(string SegmentCode, string? SegmentName);
}
