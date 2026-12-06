using System.Reflection;
using MES.Platform.Abstractions;
using MES.Platform.Data;
using MES.Platform.Line;
using MES.Platform.Stations;

namespace MES.Server;

/// <summary>
/// ACCComm 命令接口层（服务端）：对齐原项目 ACCComm user guide V2.3 的预定义命令。
/// 外部 PC 程序(工站测试机)按 ACCComm 协议通过 POST /api/comm/{command} 与仿制 MES Server 交互：
///   命令名大小写不敏感；参数为命名字典(对应 ACCCmd.Params 的 Key/Value)；返回 RTN_Code/RTN_Msg 及各命令 RTN_* 字段。
/// 预定义返回码：0 成功 / 201 连接断开(预留) / 202 连接未建立(预留) / 203 未知命令或参数/工站错误 / 204 请求被拒绝(校验或执行失败)。
/// Load/Unload 为同步执行（直接调用 StnProcess 三阶段流程），返回 CycleID 等完整结果，与现有"入队异步"REST 入口并存。
/// </summary>
public static class AccCommApi
{
    /// <summary>CycleID 自增序号（对齐原 ACC 数据库 RecID 语义，进程内单调递增）。</summary>
    private static long _cycleSeq;

    private static readonly string[] CommandNames =
    {
        "PartTypeList", "TestTypeList", "PartTypeData", "UploadData", "Load", "Unload",
        "Load_Panel", "Unload_Panel", "AuditCheck", "AuditResult", "UpdateTime", "CheckBoundary"
    };

    public static void MapAccCommApi(WebApplication app)
    {
        var group = app.MapGroup("/api/comm").WithTags("AccComm");

        // 命令清单（调试/对接用）
        group.MapGet("/commands", () => Results.Ok(new { commands = CommandNames }));

        // 命令入口：POST /api/comm/{command}
        group.MapPost("/{command}", async (string command, AccCommRequest body,
            LineManager line, StationDeviceHost devices, IServiceScopeFactory scopeFactory) =>
        {
            var p = body.Params ?? new Dictionary<string, string>();
            switch (command?.Trim().ToLowerInvariant() ?? "")
            {
                case "parttypelist": return PartTypeList();
                case "testtypelist": return TestTypeList();
                case "parttypedata": return PartTypeData(p);
                case "uploaddata": return UploadData(p);
                case "load": return await LoadAsync(p, body.StationNo ?? "", line, devices, scopeFactory);
                case "unload": return await UnloadAsync(p, body.StationNo ?? "", line, devices, scopeFactory);
                case "load_panel": return LoadPanel(p);
                case "unload_panel": return UnloadPanel(p);
                case "auditcheck": return AuditCheck();
                case "auditresult": return AuditResult(p);
                case "updatetime": return UpdateTime();
                case "checkboundary": return CheckBoundary();
                default: return Err(203, $"未知命令：{command}");
            }
        });
    }

    // ---- 2.1/2.2 PartTypeList / TestTypeList：机型/测试类型列表 ----

    /// <summary>返回全部机型列表：RTN_PartTypeList 含 PartTypeID 与描述(PartNo)，分号分隔（文档示例 "1;Mazda SA LHD 53 Nm"）。</summary>
    private static IResult PartTypeList()
    {
        var list = BomConfig.Instance.All
            .Select(b => $"{b.PartTypeID};{b.PartNo}")
            .ToArray();
        return Ok(0, "OK", new { rtnPartTypeList = list });
    }

    /// <summary>测试类型列表：语义与机型列表一致（文档响应同为 RTN_PartTypeList）。</summary>
    private static IResult TestTypeList() => PartTypeList();

    // ---- 2.3 PartTypeData：按 TestTypeID/PartTypeID 下载机型数据 ----

    /// <summary>下载机型数据：用 BOM 条目填充 RTN_N_Int/RTN_N_Real/RTN_N_String 数组（对齐原 ACC 机型参数下载）。</summary>
    private static IResult PartTypeData(Dictionary<string, string> p)
    {
        var id = Get(p, "TestTypeID", "PartTypeID");
        if (string.IsNullOrEmpty(id)) return Err(203, "缺少 TestTypeID/PartTypeID 参数。");
        var bom = BomConfig.Instance.Get(id);
        if (bom is null) return Err(204, $"机型数据 {id} 不存在。");
        var nStr = bom.Components.Select(c => c.IdName).ToArray();
        var nInt = bom.Components.Select(c => (int)c.QtyPer).ToArray();
        var nReal = bom.Components.Select(c => c.QtyPer).ToArray();
        return Ok(0, "OK", new { rtnNInt = nInt, rtnNReal = nReal, rtnNString = nStr });
    }

    // ---- 2.4 UploadData：上传机型数据 ----

    /// <summary>上传机型数据（占位）：N_String1..N_StringN 为机器上传的参数键值串，仿制项目仅接受并返回成功。</summary>
    private static IResult UploadData(Dictionary<string, string> p)
    {
        var keys = p.Keys.Where(k => k.StartsWith("N_String", StringComparison.OrdinalIgnoreCase)).ToArray();
        return Ok(0, "OK", new { uploaded = keys.Length });
    }

    // ---- 2.5 Load：同步上料 ----

    /// <summary>Load 同步执行：先按机型工艺路线校验（CanLoadAtStation），再直接调用脚本 RunLoadAsync。
    /// 返回 RTN_CycleID/RTN_StatusBits/RTN_IsRework/RTN_UnitParttypeID/RTN_OtherInfo。</summary>
    private static async Task<IResult> LoadAsync(Dictionary<string, string> p, string stationNo,
        LineManager line, StationDeviceHost devices, IServiceScopeFactory scopeFactory)
    {
        var station = FindStation(stationNo, line);
        if (station is null) return Err(203, $"工站 {stationNo} 不存在或未配置。");
        var partTypeId = Get(p, "PartTypeID") ?? "";
        var sn1 = Get(p, "SN1");
        var sn2 = Get(p, "SN2");
        if (string.IsNullOrEmpty(sn1)) return Err(203, "SN1 条码不能为空。");

        var partNo = ResolvePartNo(stationNo, partTypeId, devices);
        using var scope = scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IUnitRepository>();
        var classifier = scope.ServiceProvider.GetRequiredService<BarCodeClassifier>();

        // SN1/SN2 一起交给分类器：SN1 可以是主码或托盘码，SN2 可以是托盘码或零件码
        var plan = await classifier.ClassifyAsync(
            station.Line, partNo, sn1, null,
            string.IsNullOrEmpty(sn2) ? null : new[] { sn2 });
        if (!plan.Ok) return Err(204, $"Load 被拒绝：{plan.Error}");

        // 基础重复上料校验：主码仍在工站中时无条件拒绝，避免未配置机型/路线时重复 Load
        var loaded = await repo.GetByUnitSnAsync(plan.MainSN);
        if (loaded is not null && !string.IsNullOrEmpty(loaded.CurrentOp))
            return Err(204, $"Load 被拒绝：条码 {plan.MainSN} 已在工站 {loaded.CurrentOp} 中，不能重复上料。");

        if (!string.IsNullOrEmpty(partNo))
        {
            var check = await line.CanLoadAtStation(station.Line, stationNo, partNo, plan.MainSN, repo);
            if (!check.Ok) return Err(204, $"Load 被拒绝：{check.Error}");
        }

        var data = BuildData(station, devices, scope.ServiceProvider);
        var process = (StnProcess)Activator.CreateInstance(station.ScriptType, data, repo)!;
        var loadParam = new LoadParam
        {
            UnitSN = plan.MainSN,
            ScannedSN = sn1,
            CodeType = plan.MainSN == sn1 ? PartCodeTypes.Main : PartCodeTypes.Pallet,
            ComponentSN = plan.ComponentCodes.ToList(),
            PartNo = partNo,
            PartTypeID = partTypeId,
            PalletSN = plan.PalletSN,
            Plan = plan,
            IsPreResolved = plan.UsedDefinitions
        };
        var acc = await process.RunLoadAsync(loadParam);
        if (acc != ResultCode.Ok) return Err(204, $"Load 执行失败：{acc}");

        return Ok(0, "OK", new { rtnCycleId = NextCycleId(), rtnStatusBits = 0, rtnIsRework = 0, rtnUnitParttypeId = partTypeId, rtnOtherInfo = "" });
    }

    // ---- 2.6 Unload：同步下料 ----

    /// <summary>Unload 同步执行：先校验 Load OK 状态（CanUnloadAtStation），再直接调用脚本 RunUnloadAsync。
    /// IsOk 由 FailureBits=0 判定（对齐文档示例 StatusBits=255/FailureBits=0 → OK）；N_Real1.. 连续解析为过程数据。
    /// 返回 RTN_CycleID。</summary>
    private static async Task<IResult> UnloadAsync(Dictionary<string, string> p, string stationNo,
        LineManager line, StationDeviceHost devices, IServiceScopeFactory scopeFactory)
    {
        var station = FindStation(stationNo, line);
        if (station is null) return Err(203, $"工站 {stationNo} 不存在或未配置。");
        var partTypeId = Get(p, "PartTypeID") ?? "";
        var sn1 = Get(p, "SN1");
        var sn2 = Get(p, "SN2");
        if (string.IsNullOrEmpty(sn1)) return Err(203, "SN1 条码不能为空。");
        var statusBits = ParseUint(p, "StatusBits", 0);
        var failureBits = ParseUint(p, "FailureBits", 0);
        // 无失败位判定 OK（对齐原 ACC IsOk 语义；如需按 StatusBits 全 1 判定可调整）
        var isOk = failureBits == 0;

        var partNo = ResolvePartNo(stationNo, partTypeId, devices);
        var palletSn = Get(p, "PalletSN", "SN3");
        var requireLoadOk = ParseBool(p, "RequireLoadOk", true);
        using var scope = scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IUnitRepository>();
        var classifier = scope.ServiceProvider.GetRequiredService<BarCodeClassifier>();

        // SN1 可以是主码或托盘码，SN2 可以是托盘码或零件码，统一自动识别
        var plan = await classifier.ClassifyAsync(
            station.Line, partNo, sn1, palletSn,
            string.IsNullOrEmpty(sn2) ? null : new[] { sn2 });
        if (!plan.Ok) return Err(204, $"Unload 被拒绝：{plan.Error}");

        if (requireLoadOk)
        {
            var check = await line.CanUnloadAtStation(station.Line, stationNo, plan.MainSN, repo);
            if (!check.Ok) return Err(204, $"Unload 被拒绝：{check.Error}");
        }

        var data = BuildData(station, devices, scope.ServiceProvider);
        var process = (StnProcess)Activator.CreateInstance(station.ScriptType, data, repo)!;
        var unloadParam = new UnloadParam
        {
            UnitSN = plan.MainSN,
            ComponentSN = plan.ComponentCodes.ToList(),
            PartNo = partNo,
            IsOk = isOk,
            StatusBits = statusBits,
            FailureBits = failureBits,
            PalletSN = plan.PalletSN,
            RequireLoadOk = requireLoadOk,
            Plan = plan,
            IsPreResolved = plan.UsedDefinitions,
            NReal = ParseNReal(p)
        };
        var acc = await process.RunUnloadAsync(unloadParam);
        if (acc != ResultCode.Ok) return Err(204, $"Unload 执行失败：{acc}");

        return Ok(0, "OK", new { rtnCycleId = NextCycleId() });
    }

    // ---- 2.7/2.8 Load_Panel / Unload_Panel：面板模式（占位） ----

    /// <summary>面板上料（占位）：仿制项目暂不支持 Panel 模式，返回空 Cycle 数组与空 PanelState（文档 'Y'/'N'/'S'/'-'）。</summary>
    private static IResult LoadPanel(Dictionary<string, string> p)
        => Ok(0, "OK", new { rtnNCycleId = Array.Empty<long>(), rtnPanelState = "" });

    /// <summary>面板下料（占位）：Panel_result('P'/'F'/'-') 与 N_Real 已接收，仿制项目暂不落面板数据。</summary>
    private static IResult UnloadPanel(Dictionary<string, string> p)
        => Ok(0, "OK", new { rtnNCycleId = Array.Empty<long>() });

    // ---- 2.9/2.10 AuditCheck / AuditResult：审计（占位） ----

    /// <summary>审计检查：返回 AuditRequired=0（无需审计），对齐文档"0 表示机器审计不必要"。</summary>
    private static IResult AuditCheck()
        => Ok(0, "OK", new { rtnAuditRequired = 0, rtnAuditBits = 0 });

    /// <summary>审计结果上报（占位）：StatusBits/FailureBits/N_Real 已接收，仿制项目暂不校验审计项。</summary>
    private static IResult AuditResult(Dictionary<string, string> p)
        => Ok(0, "OK", null);

    // ---- 2.11 UpdateTime：服务器时间 ----

    /// <summary>返回服务器时间：RTN_ServerTime 格式 MM/dd/yyyy HH:mm:ss（文档示例 "10/26/2011 08:05:35"）。</summary>
    private static IResult UpdateTime()
        => Ok(0, "OK", new { rtnServerTime = DateTime.Now.ToString("MM/dd/yyyy HH:mm:ss") });

    // ---- 2.12 CheckBoundary：边界检查 ----

    /// <summary>边界检查：返回 0（无需边界），对齐文档"RTN_Code 为 0 表示无需边界"。</summary>
    private static IResult CheckBoundary()
        => Ok(0, "OK", new { rtnServerTime = DateTime.Now.ToString("MM/dd/yyyy HH:mm:ss") });

    // ---- 底层辅助（同步执行上下文构造） ----

    /// <summary>按工站号定位工站（跨产线查找）；未配置返回 null。</summary>
    private static StationRuntime? FindStation(string stationNo, LineManager line)
    {
        if (string.IsNullOrWhiteSpace(stationNo)) return null;
        var lineName = line.FindLineOfStation(stationNo);
        if (lineName is null) return null;
        return line.GetStations(lineName).FirstOrDefault(s => s.StationNo == stationNo);
    }

    /// <summary>解析机型号：优先按 PartTypeID 反查 BOM 的 PartNo，否则回退工站当前机型。</summary>
    private static string ResolvePartNo(string stationNo, string partTypeId, StationDeviceHost devices)
    {
        if (!string.IsNullOrEmpty(partTypeId))
        {
            var bom = BomConfig.Instance.Get(partTypeId);
            if (bom != null) return bom.PartNo;
        }
        return devices.Stat(stationNo).PartNo;
    }

    /// <summary>构造脚本运行数据（对齐 MesHostedService 的注入方式，供同步执行使用）。</summary>
    private static StnRunningData BuildData(StationRuntime station, StationDeviceHost devices, IServiceProvider services)
        => new()
        {
            Line = station.Line,
            StationNo = station.StationNo,
            PartNo = devices.Stat(station.StationNo).PartNo,
            Op = station.Op,
            Services = services,
            Stat = devices.Stat(station.StationNo)
        };

    /// <summary>连续解析 N_Real1..N_Real99 为过程数据；遇首个缺失项停止（对齐文档 N_Real1, [N_Real2] 可选语义）。</summary>
    private static Dictionary<string, ProcDataValue> ParseNReal(Dictionary<string, string> p)
    {
        var dict = new Dictionary<string, ProcDataValue>();
        for (var i = 1; i <= 99; i++)
        {
            var key = $"N_Real{i}";
            if (!p.TryGetValue(key, out var v) || !double.TryParse(v, out var val)) break;
            dict[key] = new ProcDataValue { DataCfgName = key, Value = val };
        }
        return dict;
    }

    private static long NextCycleId() => Interlocked.Increment(ref _cycleSeq);

    private static uint ParseUint(Dictionary<string, string> p, string key, uint def)
        => p.TryGetValue(key, out var v) && uint.TryParse(v, out var r) ? r : def;

    /// <summary>解析布尔参数：支持 true/1/yes 与 false/0/no，缺省返回默认值。</summary>
    private static bool ParseBool(Dictionary<string, string> p, string key, bool def)
    {
        var v = Get(p, key);
        if (string.IsNullOrEmpty(v)) return def;
        return v.Equals("true", StringComparison.OrdinalIgnoreCase)
            || v == "1"
            || v.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>按候选键名取首个非空值（键名大小写不敏感，对齐 ACCCmd.Params 命名）。</summary>
    private static string? Get(Dictionary<string, string> p, params string[] keys)
    {
        foreach (var k in keys)
        {
            var hit = p.FirstOrDefault(kv => string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase));
            if (hit.Key != null && !string.IsNullOrEmpty(hit.Value)) return hit.Value;
        }
        return null;
    }

    /// <summary>合并命令特有字段构造统一响应：{ rtnCode, rtnMsg, ...extra }。</summary>
    private static IResult Ok(int code, string msg, object? extra)
    {
        var body = new Dictionary<string, object?>
        {
            ["rtnCode"] = code,
            ["rtnMsg"] = msg
        };
        if (extra != null)
        {
            foreach (var prop in extra.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
                body[ToCamel(prop.Name)] = prop.GetValue(extra);
        }
        return Results.Ok(body);
    }

    /// <summary>属性名转首字母小写（RtnPartTypeList → rtnPartTypeList）。</summary>
    private static string ToCamel(string name)
        => char.ToLowerInvariant(name[0]) + name[1..];

    private static IResult Err(int code, string msg) => Ok(code, msg, null);
}

/// <summary>ACCComm 命令请求体：StationNo 定位工站（对应 ACCComm.Station 属性），Params 为命名字典（对应 ACCCmd.Params）。</summary>
public record AccCommRequest(string? StationNo, Dictionary<string, string>? Params);
