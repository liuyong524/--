using System.Reflection;
using MES.Platform.Abstractions;
using MES.Platform.Contracts;
using MES.Platform.Data;
using MES.Platform.Hosting;
using MES.Platform.Line;
using MES.Platform.Scripts;
using MES.Platform.Stations;
using MES.Server.Hubs;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace MES.Server;

/// <summary>
/// MES 自动循环：定期从 LineManager 遍历已启动工站，从"工站设备注册中心"取该工站独立的模拟 PLC，
/// 依次消费 Load → Assemble → Unload 三阶段队列，交给对应 StnProcess 执行流程并落库。
/// 每个工站的处理独立 try-catch 隔离，单个脚本/DB 异常不会中断整个循环。
/// 每 tick 通过 IServiceScopeFactory 创建短期作用域以正确消费 Scoped 的 DbContext/Repository。
/// </summary>
public class MesHostedService : BackgroundService
{
    private readonly LineManager _line;
    private readonly StationDeviceHost _devices;
    private readonly MesRunState _state;
    private readonly ScriptLoader _loader;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHubContext<MesHub, IMesHub> _hub;
    private readonly ILogger<MesHostedService> _logger;

    public MesHostedService(LineManager line, StationDeviceHost devices, MesRunState state,
        ScriptLoader loader, IServiceScopeFactory scopeFactory, IHubContext<MesHub, IMesHub> hub,
        ILogger<MesHostedService> logger)
    {
        _line = line;
        _devices = devices;
        _state = state;
        _loader = loader;
        _scopeFactory = scopeFactory;
        _hub = hub;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using (var scope = _scopeFactory.CreateScope())
        {
            var ctx = scope.ServiceProvider.GetRequiredService<MesDbContext>();
            ctx.Database.EnsureCreated();
            // 已有库补齐新增列（EnsureCreated 不为已存在库加列；保留既有配置数据，不删库重建）
            EnsureSchemaUpgrades(ctx);
            // 已有库补齐新增表：机型条码定义（EnsureCreated 不会为已存在库创建新表）
            EnsurePartCodeTable(ctx);
            // 启动时先恢复产线/工站配置（含脚本类型与启停状态），再加载工艺路由配置到内存
            var pluginTypes = _loader.ScanForStnTypes(Path.Combine(AppContext.BaseDirectory, "plugins"));
            _line.LoadLineCfg(ctx, fullName => string.IsNullOrEmpty(fullName)
                ? typeof(DefaultStnProcess)
                : pluginTypes.FirstOrDefault(t => t.FullName == fullName));
            _line.LoadRoutingCfg(ctx);
        }
        InitializePlugins();
        _logger.LogInformation("MES 自动循环已启动，按工站路由模拟 PLC。");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await TickAsync();
            }
            catch (Exception ex)
            {
                // 整体循环防御：任何未捕获异常都不应杀死后台服务。
                _logger.LogError(ex, "MES 自动循环整体执行异常，隔离后继续。");
            }
            await Task.Delay(2000, stoppingToken);
        }
    }

    /// <summary>加载 plugins 目录中各插件库的 IServerInit 实现并调用 Init（对齐原 ACC ServerInit 机制）。</summary>
    private void InitializePlugins()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "plugins");
        if (!Directory.Exists(dir)) return;
        foreach (var dll in Directory.EnumerateFiles(dir, "*.dll"))
        {
            try
            {
                var asm = Assembly.LoadFrom(dll);
                foreach (var type in asm.GetTypes())
                {
                    if (type.IsAbstract || !typeof(IServerInit).IsAssignableFrom(type)) continue;
                    if (Activator.CreateInstance(type) is IServerInit init)
                    {
                        init.Init();
                        _logger.LogInformation("插件初始化完成：{Type}", type.FullName);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "插件 {Dll} 初始化失败，已跳过。", dll);
            }
        }
    }

    private async Task TickAsync()
    {
        foreach (var station in _line.GetRunningAll())
        {
            try
            {
                await ProcessStationAsync(station);
            }
            catch (Exception ex)
            {
                _state.Add(new MesRunRecord("", station.StationNo, (int)ResultCode.InternalError, false, DateTime.Now));
                _logger.LogError(ex, "工站 {Station} 处理发生异常，已隔离并继续循环。", station.StationNo);
            }
        }
    }

    private async Task ProcessStationAsync(StationRuntime station)
    {
        var dev = _devices.GetOrAdd(station.StationNo);
        var loop = new StationLoop(
            load => RunStageAsync(station, load.UnitSN, (data, repo) => CreateProcess(station, data, repo).RunLoadAsync(load)),
            assemble => RunStageAsync(station, assemble.UnitSN, (data, repo) => CreateProcess(station, data, repo).RunAssembleAsync(assemble)),
            unload => RunStageAsync(station, unload.UnitSN, (data, repo) => CreateProcess(station, data, repo).RunUnloadAsync(unload)));
        await loop.TickAsync(dev);
    }

    private async Task RunStageAsync(StationRuntime station, string unitSn,
        Func<StnRunningData, IUnitRepository, Task<ResultCode>> work)
    {
        using var scope = _scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IUnitRepository>();
        var data = new StnRunningData
        {
            Line = station.Line,
            StationNo = station.StationNo,
            // 工站实际机型（对齐 Monitor 展示；原硬编码 FAN-SAMPLE 与运行时不一致）
            PartNo = _devices.Stat(station.StationNo).PartNo,
            Op = station.Op,
            Services = scope.ServiceProvider,
            Stat = _devices.Stat(station.StationNo)
        };
        var acc = await work(data, repo);
        var saved = acc == ResultCode.Ok;
        var rec = new MesRunRecord(unitSn, station.StationNo, (int)acc, saved, DateTime.Now);
        _state.Add(rec);
        _logger.LogInformation("工站 {Station} 处理 {UnitSN} -> Result={Result}", station.StationNo, unitSn, acc);
        await _hub.Clients.All.RunRecord(new RunRecordDto(rec.UnitSN, rec.StationNo, rec.Result, rec.Saved, rec.At));
    }

    private static StnProcess CreateProcess(StationRuntime station, StnRunningData data, IUnitRepository repo)
        => (StnProcess)Activator.CreateInstance(station.ScriptType, data, repo)!;

    /// <summary>
    /// 为已存在的库补充新增列（EnsureCreated 不会为已存在库加列；此处理保留配置数据，避免删库重建）。
    /// 当前补列：WipUnits.LastUnloadOp（条码路由进度）。
    /// </summary>
    private static void EnsureSchemaUpgrades(MesDbContext ctx)
    {
        var conn = ctx.Database.GetDbConnection();
        var wasOpen = conn.State == System.Data.ConnectionState.Open;
        if (!wasOpen) conn.Open();
        try
        {
            using var cmd = conn.CreateCommand();
            var isSqlite = ctx.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite";
            cmd.CommandText = isSqlite
                ? "SELECT COUNT(*) FROM pragma_table_info('WipUnits') WHERE name = 'LastUnloadOp';"
                : "SELECT COUNT(*) FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_NAME = 'WipUnits' AND COLUMN_NAME = 'LastUnloadOp';";
            var exists = Convert.ToInt64(cmd.ExecuteScalar()) > 0;
            if (!exists)
            {
                cmd.CommandText = isSqlite
                    ? "ALTER TABLE \"WipUnits\" ADD COLUMN \"LastUnloadOp\" TEXT NOT NULL DEFAULT '';"
                    : "ALTER TABLE [WipUnits] ADD [LastUnloadOp] nvarchar(max) NOT NULL DEFAULT '';";
                cmd.ExecuteNonQuery();
            }
        }
        finally
        {
            if (!wasOpen) conn.Close();
        }
    }

    /// <summary>
    /// 为已存在的库补充机型条码定义表（PartCodeCfgs）。
    /// SQLite 与 SQL Server 分别使用幂等建表语句，保留既有配置数据。
    /// </summary>
    private static void EnsurePartCodeTable(MesDbContext ctx)
    {
        if (ctx.Database.IsSqlite())
        {
            ctx.Database.ExecuteSqlRaw("""
                CREATE TABLE IF NOT EXISTS "PartCodeCfgs" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_PartCodeCfgs" PRIMARY KEY AUTOINCREMENT,
                    "Line" TEXT NOT NULL,
                    "PartNo" TEXT NOT NULL,
                    "CodeType" TEXT NOT NULL,
                    "Name" TEXT NOT NULL,
                    "Pattern" TEXT NOT NULL,
                    "Required" INTEGER NOT NULL,
                    "Sequence" INTEGER NOT NULL
                );
                """);
            ctx.Database.ExecuteSqlRaw("""
                CREATE INDEX IF NOT EXISTS "IX_PartCodeCfgs_Line_PartNo_CodeType"
                ON "PartCodeCfgs" ("Line", "PartNo", "CodeType");
                """);
            return;
        }

        ctx.Database.ExecuteSqlRaw("""
            IF OBJECT_ID(N'PartCodeCfgs', N'U') IS NULL
            BEGIN
                CREATE TABLE [PartCodeCfgs] (
                    [Id] bigint NOT NULL IDENTITY,
                    [Line] nvarchar(max) NOT NULL,
                    [PartNo] nvarchar(max) NOT NULL,
                    [CodeType] nvarchar(max) NOT NULL,
                    [Name] nvarchar(max) NOT NULL,
                    [Pattern] nvarchar(max) NOT NULL,
                    [Required] bit NOT NULL,
                    [Sequence] int NOT NULL,
                    CONSTRAINT [PK_PartCodeCfgs] PRIMARY KEY ([Id])
                );
                CREATE INDEX [IX_PartCodeCfgs_Line_PartNo_CodeType]
                ON [PartCodeCfgs] ([Line], [PartNo], [CodeType]);
            END
            """);
    }
}
