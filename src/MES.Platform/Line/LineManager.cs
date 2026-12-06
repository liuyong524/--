using System.Collections.Concurrent;
using MES.Platform.Data;
using MES.Platform.Stations;
using Microsoft.EntityFrameworkCore;

namespace MES.Platform.Line;

/// <summary>
/// 产线/工序/工站管理与工艺路由：
/// 产线 -> 工序(OP, 按 Sequence 排序) -> 工站(挂载到工序)。
/// 路由：给定当前工站(及可选机型 PartNo)，返回按工艺路线/机型路线/全局工序顺序的下一工站。
/// 对齐原 ACC acc_lineop_cfg / acc_line_stn_cfg / acc_line_partno_cfg / acc_routing_cfg /
/// acc_routingstep_cfg / acc_line_segment_cfg 机制。
/// </summary>
public class LineManager
{
    private readonly ConcurrentDictionary<string, Type> _registry = new();
    private readonly ConcurrentDictionary<(string, string), StationRuntime> _running = new();
    // 配置层：产线 -> (工站号 -> 运行时)。工站配置常驻，与运行集分离，供启停复用不丢失。
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, StationRuntime>> _lines = new();
    // 工序层：产线 -> (op -> OpCfg)。
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, OpCfg>> _ops = new();
    // 机型路由：产线 -> (partNo -> PartRoute)。
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, PartRoute>> _partRoutes = new();
    // 工艺路线：产线 -> (routeName -> LineRouting)。
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, LineRouting>> _routings = new();
    // 线体段：产线 -> (segmentCode -> LineSegment)。
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, LineSegment>> _segments = new();

    public void RegisterStation(string stationNo, Type scriptType)
    {
        _registry[stationNo] = scriptType;
    }

    public void StartLine(string line, IEnumerable<string> stationNos)
    {
        foreach (var stationNo in stationNos)
        {
            if (!_registry.TryGetValue(stationNo, out var type))
                continue;
            _running[(line, stationNo)] = new StationRuntime
            {
                Line = line,
                StationNo = stationNo,
                ScriptType = type,
                Running = true
            };
        }
    }

    public bool HasStation(string line, string stationNo)
    {
        return _running.ContainsKey((line, stationNo));
    }

    public IEnumerable<StationRuntime> GetRunning(string line)
    {
        return _running.Values.Where(r => r.Line == line);
    }

    public IEnumerable<StationRuntime> GetRunningAll()
    {
        return _running.Values;
    }

    /// <summary>建立一条空产线（幂等，重复添加不产生重复产线）。</summary>
    public void AddLine(string line)
    {
        _lines.TryAdd(line, new ConcurrentDictionary<string, StationRuntime>());
    }

    /// <summary>
    /// 在指定产线下添加工作位：先确保产线存在；scriptType 为 null 时自动绑定平台内置默认脚本
    /// <see cref="DefaultStnProcess"/>（即生成默认脚本）。写入配置层并纳入运行集（Running=true）。
    /// 重复 stationNo 时覆盖为该产线该编号的运行时。
    /// </summary>
    public void AddStation(string line, string stationNo, Type? scriptType = null)
    {
        var type = scriptType ?? typeof(DefaultStnProcess);
        var rt = new StationRuntime
        {
            Line = line,
            StationNo = stationNo,
            ScriptType = type,
            Running = true
        };
        var stations = _lines.GetOrAdd(line, _ => new ConcurrentDictionary<string, StationRuntime>());
        stations[stationNo] = rt;
        _running[(line, stationNo)] = rt;
    }

    /// <summary>
    /// 切换已配置工站的启停状态：仅改变 Running 并维护运行集（启动=进运行集，关闭=移出运行集），
    /// 不影响配置层，停止后再启动可复用原配置。
    /// </summary>
    public void SetRunning(string line, string stationNo, bool running)
    {
        if (_lines.TryGetValue(line, out var sts) && sts.TryGetValue(stationNo, out var rt))
        {
            rt.Running = running;
            if (running) _running[(line, stationNo)] = rt;
            else _running.TryRemove((line, stationNo), out _);
        }
    }

    /// <summary>返回所有已建产线名。</summary>
    public IEnumerable<string> GetLines()
    {
        return _lines.Keys;
    }

    /// <summary>返回指定产线下所有已配置工作位（含停止状态的配置）；产线不存在或为空时返回空集合。</summary>
    public IEnumerable<StationRuntime> GetStations(string line)
    {
        if (!_lines.TryGetValue(line, out var sts))
            return Enumerable.Empty<StationRuntime>();
        return sts.Values;
    }

    // ---- 工序(OP) ----

    /// <summary>添加/更新一个工序（幂等，重复 op 覆盖其描述与顺序）。</summary>
    public void AddOp(string line, string op, string description, int sequence)
    {
        var ops = _ops.GetOrAdd(line, _ => new ConcurrentDictionary<string, OpCfg>());
        ops[op] = new OpCfg { Line = line, Op = op, Description = description, Sequence = sequence };
    }

    /// <summary>返回指定产线全部工序，按 Sequence 升序。</summary>
    public IEnumerable<OpCfg> GetOps(string line)
    {
        if (!_ops.TryGetValue(line, out var ops))
            return Enumerable.Empty<OpCfg>();
        return ops.Values.OrderBy(o => o.Sequence);
    }

    /// <summary>将工站挂载到指定工序（对齐原 ACC acc_line_stn_cfg 中 stn 归属 op）。</summary>
    public void AssignStationToOp(string line, string stationNo, string op)
    {
        if (_lines.TryGetValue(line, out var sts) && sts.TryGetValue(stationNo, out var rt))
            rt.Op = op;
    }

    // ---- 机型工艺路线 ----

    /// <summary>注册机型工艺路线：partNo 关联 routeName 与有序工序序列。</summary>
    public void AddPartRoute(string line, string partNo, string routeName, IEnumerable<string> ops)
    {
        var m = _partRoutes.GetOrAdd(line, _ => new ConcurrentDictionary<string, PartRoute>());
        m[partNo] = new PartRoute { Line = line, PartNo = partNo, RouteName = routeName, Ops = ops.ToList() };
    }

    /// <summary>查询机型工艺路线；未注册返回 null。</summary>
    public PartRoute? GetPartRoute(string line, string partNo)
    {
        return _partRoutes.TryGetValue(line, out var m) && m.TryGetValue(partNo, out var r) ? r : null;
    }

    /// <summary>返回指定产线全部机型工艺路线。</summary>
    public IEnumerable<PartRoute> GetPartRoutes(string line)
    {
        if (!_partRoutes.TryGetValue(line, out var m))
            return Enumerable.Empty<PartRoute>();
        return m.Values;
    }

    // ---- 工艺路线(定义 + 步骤) ----

    /// <summary>注册/覆盖一条工艺路线（routeName 为键，同一产线下同名路线保留最新版本）。</summary>
    public void AddRouting(string line, string routeName, string rev, IEnumerable<RoutingStep> steps)
    {
        var m = _routings.GetOrAdd(line, _ => new ConcurrentDictionary<string, LineRouting>());
        m[routeName] = new LineRouting { Line = line, RouteName = routeName, Rev = rev, Steps = steps.ToList() };
    }

    /// <summary>返回指定产线全部工艺路线。</summary>
    public IEnumerable<LineRouting> GetRoutings(string line)
    {
        if (!_routings.TryGetValue(line, out var m))
            return Enumerable.Empty<LineRouting>();
        return m.Values;
    }

    /// <summary>查询指定产线下的工艺路线；未注册返回 null。</summary>
    public LineRouting? GetRouting(string line, string routeName)
    {
        return _routings.TryGetValue(line, out var m) && m.TryGetValue(routeName, out var r) ? r : null;
    }

    /// <summary>返回指定路线包含的工序(OP)有序序列；路线不存在返回空。</summary>
    public List<string> GetRoutingOps(string line, string routeName)
    {
        return GetRouting(line, routeName)?.Ops ?? new List<string>();
    }

    // ---- 线体段 ----

    /// <summary>注册/覆盖一个线体段。</summary>
    public void AddSegment(string line, string segmentCode, string segmentName)
    {
        var m = _segments.GetOrAdd(line, _ => new ConcurrentDictionary<string, LineSegment>());
        m[segmentCode] = new LineSegment { Line = line, SegmentCode = segmentCode, SegmentName = segmentName };
    }

    /// <summary>返回指定产线全部线体段。</summary>
    public IEnumerable<LineSegment> GetSegments(string line)
    {
        if (!_segments.TryGetValue(line, out var m))
            return Enumerable.Empty<LineSegment>();
        return m.Values;
    }

    // ---- 路由 ----

    /// <summary>
    /// 返回当前工站按工艺路线应流入的下一工站（供工艺路由查询与按条码查下一站使用）。
    /// 路由优先级：1) 机型工艺路线（按工序序列）；2) 工艺路线步骤的 NextOp；
    /// 3) 产线全局工序顺序兜底。走到末工序/末步返回 null（该工站为产线终点）。
    /// </summary>
    public StationRuntime? GetNextStation(string line, string stationNo, string? partNo = null)
    {
        var cur = GetStations(line).FirstOrDefault(s => s.StationNo == stationNo);
        if (cur is null) return null;

        // 1. 机型工艺路线优先
        if (!string.IsNullOrEmpty(partNo) && GetPartRoute(line, partNo) is { } pr)
        {
            var idx = pr.Ops.IndexOf(cur.Op);
            if (idx >= 0)
            {
                for (var i = idx + 1; i < pr.Ops.Count; i++)
                {
                    var first = FirstStationOfOp(line, pr.Ops[i]);
                    if (first != null) return first;
                }
                return null;
            }
        }

        // 2. 工艺路线(LineRouting + RoutingStep) 的 NextOp 路由
        if (GetRoutingStepOfOp(line, cur.Op) is { } step)
        {
            foreach (var nextOp in step.NextOp)
            {
                var first = FirstStationOfOp(line, nextOp);
                if (first != null) return first;
            }
            return null; // LastOP / Standalone / 无可达工序 -> 产线终点
        }

        // 3. 全局工序顺序路由（兜底）
        var ops = GetOps(line).ToList();
        var idx2 = ops.FindIndex(o => o.Op == cur.Op);
        if (idx2 < 0) return null;
        for (var i = idx2 + 1; i < ops.Count; i++)
        {
            var first = FirstStationOfOp(line, ops[i].Op);
            if (first != null) return first;
        }
        return null;
    }

    /// <summary>
    /// NextStep 查询：任何时间按条码查询其机型与下一工站，不依赖条码上/下料状态。
    /// 用条码反查 WIP 得到机型 PartNo；再按条码当前位置（在站 CurrentOp=工站号，已下料 LastUnloadOp=工序码）
    /// 经 <see cref="GetNextStation"/> 计算下一工站。无 WIP 记录返回 (null, null)。
    /// </summary>
    public async Task<(string? PartNo, string? NextStation)> QueryNextStepAsync(string unitSn, IUnitRepository repo)
    {
        var unit = await repo.GetByUnitSnAsync(unitSn);
        if (unit is null)
            return (null, null);

        var partNo = unit.PartNo;
        var fromStation = ResolveCurrentStation(unit);
        if (fromStation is null)
            return (partNo, null);

        var line = FindLineOfStation(fromStation);
        if (line is null)
            return (partNo, null);

        var next = GetNextStation(line, fromStation, string.IsNullOrEmpty(partNo) ? null : partNo);
        return (partNo, next?.StationNo);
    }

    /// <summary>定位条码当前所在工站号：在站取 CurrentOp；已下料按最近完成工序 LastUnloadOp 取该工序首个工站（跨产线）。</summary>
    private string? ResolveCurrentStation(WipUnit unit)
    {
        if (!string.IsNullOrEmpty(unit.CurrentOp))
            return unit.CurrentOp;
        if (!string.IsNullOrEmpty(unit.LastUnloadOp))
            return GetLines()
                .SelectMany(line => GetStations(line))
                .Where(s => s.Op == unit.LastUnloadOp)
                .OrderBy(s => s.StationNo)
                .FirstOrDefault()?.StationNo;
        return null;
    }

    /// <summary>
    /// 上料路由校验：按机型工艺路线顺序有状态校验（对齐现场"新条码只能首工序上料，Unload OK 后才能下一工序上料"）。
    /// 规则：
    ///   1) 机型工艺路线必须存在，且工站已挂载工序；
    ///   2) 新条码（无 WIP 记录或尚未完成任何工序）只能在路线首工序对应的工站上料；
    ///   3) 条码在产线中（已上料未下料）不得重复上料；
    ///   4) 条码已完成上一工序（Unload OK）后，只能在路线下一工序对应的工站上料。
    /// 返回 Ok=false 时 Error 给出具体原因。
    /// </summary>
    public async Task<(bool Ok, string? Error)> CanLoadAtStation(string line, string stationNo, string partNo, string unitSn, IUnitRepository repo)
    {
        var station = GetStations(line).FirstOrDefault(s => s.StationNo == stationNo);
        var route = GetPartRoute(line, partNo);
        if (route is null)
        {
            return (false, $"机型 {partNo} 未配置工艺路线。");
        }
        if (station is null || string.IsNullOrEmpty(station.Op))
        {
            return (false, $"工站 {stationNo} 未挂载工序，无法校验机型 {partNo} 的工艺路线。");
        }
        if (!route.Ops.Contains(station.Op))
        {
            return (false, $"机型 {partNo} 的工艺路线不包含工站 {stationNo} 的工序 {station.Op}。");
        }

        var unit = await repo.GetByUnitSnAsync(unitSn);
        if (unit is null)
        {
            // 新条码：只能在路线首工序上料
            if (station.Op != route.Ops[0])
            {
                return (false, $"新条码 {unitSn} 只能在该机型首工序 {route.Ops[0]} 上料，当前工站 {stationNo} 工序为 {station.Op}。");
            }
            return (true, null);
        }

        // 已在产线中（上料未下料）：不得重复上料
        if (!string.IsNullOrEmpty(unit.CurrentOp))
        {
            return (false, $"条码 {unitSn} 已在产线工站 {unit.CurrentOp} 中，不能再次上料。");
        }

        // 机型一致性：流转进度须相对同一机型路线
        if (!string.IsNullOrEmpty(unit.PartNo) && unit.PartNo != partNo)
        {
            return (false, $"条码 {unitSn} 已按机型 {unit.PartNo} 流转，不能以机型 {partNo} 上料。");
        }

        // 已完成工序的下一工序：按路线顺序
        var idx = route.Ops.IndexOf(unit.LastUnloadOp);
        if (idx < 0)
        {
            // 尚未完成任何工序：按新条码处理，仅首工序可上料
            if (station.Op != route.Ops[0])
            {
                return (false, $"条码 {unitSn} 尚未完成任何工序，只能在首工序 {route.Ops[0]} 上料。");
            }
            return (true, null);
        }
        if (idx == route.Ops.Count - 1)
        {
            return (false, $"条码 {unitSn} 已完成末工序 {unit.LastUnloadOp}，无下一工序可上料。");
        }
        var nextOp = route.Ops[idx + 1];
        if (station.Op != nextOp)
        {
            return (false, $"条码 {unitSn} 已完成工序 {unit.LastUnloadOp}，须按路线顺序在下一工序 {nextOp} 上料，当前为 {station.Op}。");
        }
        return (true, null);
    }

    /// <summary>
    /// 下料校验：条码必须处于"当前在本工站上料中"（Load OK）状态才能下料。
    /// 规则：
    ///   1) 未上料（无 WIP 记录）的条码不得下料；
    ///   2) 已下料（CurrentOp 为空）的条码不得重复下料；
    ///   3) 条码当前在其他工站上料时，只能在该工站下料。
    /// 返回 Ok=false 时 Error 给出具体原因。
    /// </summary>
    public async Task<(bool Ok, string? Error)> CanUnloadAtStation(string line, string stationNo, string unitSn, IUnitRepository repo)
    {
        var station = GetStations(line).FirstOrDefault(s => s.StationNo == stationNo);
        if (station is null || string.IsNullOrEmpty(station.Op))
        {
            return (false, $"工站 {stationNo} 未挂载工序，无法校验下料。");
        }

        var unit = await repo.GetByUnitSnAsync(unitSn);
        if (unit is null)
        {
            // 未上料的新条码：不能下料
            return (false, $"条码 {unitSn} 尚未上料，不能下料。");
        }

        if (string.IsNullOrEmpty(unit.CurrentOp))
        {
            // 已下料：不能重复下料
            return (false, $"条码 {unitSn} 已下料，不能重复下料。");
        }

        if (unit.CurrentOp != stationNo)
        {
            // 条码在别的工站上料中：只能在该工站下料
            return (false, $"条码 {unitSn} 当前在工站 {unit.CurrentOp}，不能在本工站 {stationNo} 下料。");
        }

        return (true, null);
    }

    /// <summary>指定工序下的第一个工站（按站号升序）；该工序无工站返回 null。</summary>
    private StationRuntime? FirstStationOfOp(string line, string op)
    {
        return GetStations(line).Where(s => s.Op == op).OrderBy(s => s.StationNo).FirstOrDefault();
    }

    /// <summary>查找包含指定工站的产线名（工站号唯一归属场景，找不到返回 null）。</summary>
    public string? FindLineOfStation(string stationNo)
    {
        foreach (var kv in _lines)
        {
            if (kv.Value.ContainsKey(stationNo)) return kv.Key;
        }
        return null;
    }

    /// <summary>查找当前工序在任意工艺路线中启用的路由步骤；无则返回 null。</summary>
    private RoutingStep? GetRoutingStepOfOp(string line, string op)
    {
        if (!_routings.TryGetValue(line, out var m)) return null;
        foreach (var r in m.Values)
        {
            var step = r.Steps.FirstOrDefault(s => s.Enable && s.Op == op);
            if (step != null) return step;
        }
        return null;
    }

    // ---- 数据库加载 ----

    /// <summary>
    /// 从数据库加载产线与工站配置到内存（对齐原 ACC acc_line_cfg / acc_line_stn_cfg）。
    /// resolveScriptType：按持久化的脚本类型全名解析脚本类型；返回 null 时回退默认脚本。
    /// 加载顺序：产线 -> 工站(含脚本类型与启停状态)。工序挂载 OP 由 LoadRoutingCfg 恢复。
    /// </summary>
    public void LoadLineCfg(MesDbContext ctx, Func<string, Type?> resolveScriptType)
    {
        foreach (var l in ctx.LineCfgs.AsNoTracking())
            AddLine(l.Line);

        foreach (var s in ctx.StationCfgs.AsNoTracking())
        {
            var type = resolveScriptType(s.ScriptTypeFullName);
            AddStation(s.Line, s.StationNo, type);
            SetRunning(s.Line, s.StationNo, s.Running);
        }
    }

    /// <summary>
    /// 从数据库加载工艺路由配置到内存（对齐原 ACC 路由表）。
    /// 加载顺序：工序 -> 工站挂载 -> 线体段 -> 工艺路线(定义+步骤) -> 机型路线(依赖路线工序序列)。
    /// </summary>
    public void LoadRoutingCfg(MesDbContext ctx)
    {
        foreach (var op in ctx.OpCfgs.AsNoTracking().OrderBy(o => o.Sequence))
            AddOp(op.Line, op.Op, op.Description, op.Sequence);

        foreach (var stn in ctx.StationOpCfgs.AsNoTracking())
            AssignStationToOp(stn.Line, stn.StationNo, stn.Op);

        foreach (var seg in ctx.LineSegmentCfgs.AsNoTracking())
            AddSegment(seg.Line, seg.SegmentCode, seg.SegmentName);

        foreach (var route in ctx.LineRoutingCfgs.AsNoTracking())
        {
            var steps = ctx.RoutingStepCfgs.AsNoTracking()
                .Where(s => s.Line == route.Line && s.RouteName == route.RouteName && s.Rev == route.Rev)
                .OrderBy(s => s.Id)
                .Select(s => new RoutingStep
                {
                    Op = s.Op,
                    PreOp = RouteParse.SplitOps(s.PreOp),
                    NextOp = RouteParse.SplitOps(s.NextOp),
                    Description = s.Description,
                    Status = s.Status,
                    Enable = s.Enable,
                    SegmentCode = s.SegmentCode
                }).ToList();
            AddRouting(route.Line, route.RouteName, route.Rev, steps);
        }

        foreach (var pr in ctx.PartRouteCfgs.AsNoTracking())
        {
            var ops = GetRoutingOps(pr.Line, pr.RouteName);
            AddPartRoute(pr.Line, pr.PartNo, pr.RouteName, ops);
        }
    }
}
