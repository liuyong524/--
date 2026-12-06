using System.Collections.Concurrent;

namespace MES.EdgeGateway.Plc;

/// <summary>
/// 模拟 PLC：用内存标签模拟 PLC 地址，便于在无真实设备时验证触发、握手和 ACCComm 调用。
/// 通过本地 API 写入标签值，即可模拟 PLC 请求位与条码数据。
/// </summary>
public class SimulatedPlcClient : IPlcClient
{
    private readonly ConcurrentDictionary<string, string> _tags = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<SimulatedPlcClient> _logger;

    public SimulatedPlcClient(PlcOptions options, ILogger<SimulatedPlcClient> logger)
    {
        _logger = logger;
        foreach (var tag in options.Tags)
        {
            if (!string.IsNullOrWhiteSpace(tag.Name))
                _tags[tag.Name] = tag.InitialValue ?? "";
        }
    }

    public bool IsConnected { get; private set; }
    public string Protocol => "Simulated";

    public Task ConnectAsync(CancellationToken cancellationToken)
    {
        IsConnected = true;
        _logger.LogInformation("模拟 PLC 已连接，标签数量 {Count}。", _tags.Count);
        return Task.CompletedTask;
    }

    public Task<string> ReadTagAsync(string name, CancellationToken cancellationToken)
        => Task.FromResult(_tags.TryGetValue(name, out var value) ? value : "");

    public Task WriteTagAsync(string name, string value, CancellationToken cancellationToken)
    {
        _tags[name] = value ?? "";
        return Task.CompletedTask;
    }

    public IReadOnlyDictionary<string, string> Snapshot()
        => new Dictionary<string, string>(_tags, StringComparer.OrdinalIgnoreCase);
}
