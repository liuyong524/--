namespace MES.EdgeGateway.Plc;

/// <summary>为每个工位启动独立的 PLC 轮询任务。</summary>
public class PlcHostedService : BackgroundService
{
    private readonly StationRegistry _registry;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<PlcHostedService> _logger;

    public PlcHostedService(StationRegistry registry, ILoggerFactory loggerFactory, ILogger<PlcHostedService> logger)
    {
        _registry = registry;
        _loggerFactory = loggerFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_registry.All.Count == 0)
        {
            _logger.LogWarning("未配置任何工位，PLC 轮询未启动。");
            return;
        }

        var tasks = _registry.All
            .Select(station => new PlcStationPoller(
                station, _loggerFactory.CreateLogger<PlcStationPoller>()).RunAsync(stoppingToken))
            .ToArray();

        _logger.LogInformation("已启动 {Count} 个工位的 PLC 轮询任务。", tasks.Length);
        await Task.WhenAll(tasks);
    }
}
