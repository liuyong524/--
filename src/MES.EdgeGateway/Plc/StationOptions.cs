using System.Security.Cryptography;
using System.Text;

namespace MES.EdgeGateway.Plc;

/// <summary>一个工位的网关配置：身份、登录 Token 与独立 PLC 配置。</summary>
public class StationDefinition
{
    public string Id { get; set; } = "";
    public string Line { get; set; } = "";
    public string StationNo { get; set; } = "";
    public string Name { get; set; } = "";
    public string Token { get; set; } = "";
    public PlcOptions Plc { get; set; } = new();
}

/// <summary>一个工位的运行时：PLC 客户端、状态、ACCComm 客户端。</summary>
public class StationRuntime
{
    public StationRuntime(StationDefinition definition, IPlcClient plc, PlcRuntimeState state, MesAccCommClient mes)
    {
        Definition = definition;
        Plc = plc;
        State = state;
        Mes = mes;
    }

    public StationDefinition Definition { get; }
    public IPlcClient Plc { get; }
    public PlcRuntimeState State { get; }
    public MesAccCommClient Mes { get; }
}

/// <summary>
/// 工位注册表：读取 Gateway:Stations 并为每个工位创建独立的模拟 PLC、状态和 ACCComm 客户端。
/// 兼容旧的单工位配置 Gateway:Station + Gateway:Auth:Token + 顶层 Plc。
/// </summary>
public class StationRegistry
{
    private readonly List<StationRuntime> _all = new();
    private readonly Dictionary<string, StationRuntime> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly ILogger<StationRegistry> _logger;

    public StationRegistry(IConfiguration configuration, ILoggerFactory loggerFactory)
    {
        _logger = loggerFactory.CreateLogger<StationRegistry>();
        var gateway = configuration.GetSection("Gateway");
        var mesServer = (gateway["MesServer"] ?? "http://localhost:55129").TrimEnd('/');
        var globalPlc = configuration.GetSection("Plc").Get<PlcOptions>() ?? new PlcOptions();

        var stations = gateway.GetSection("Stations").Get<List<StationDefinition>>() ?? new List<StationDefinition>();
        if (stations.Count == 0)
        {
            var single = gateway.GetSection("Station");
            if (single.Exists())
            {
                stations.Add(new StationDefinition
                {
                    Id = single["StationNo"] ?? "Station",
                    Line = single["Line"] ?? "",
                    StationNo = single["StationNo"] ?? "",
                    Name = single["Name"] ?? single["StationNo"] ?? "工站",
                    Token = gateway["Auth:Token"] ?? "station-token-change-me",
                    Plc = globalPlc
                });
            }
        }

        var index = 0;
        foreach (var def in stations)
        {
            index++;
            if (string.IsNullOrWhiteSpace(def.Id))
                def.Id = string.IsNullOrWhiteSpace(def.StationNo) ? $"S{index}" : def.StationNo;
            if (string.IsNullOrWhiteSpace(def.Name))
                def.Name = def.StationNo;

            var plcOptions = def.Plc;
            if (plcOptions is null || (plcOptions.Tags.Count == 0 && plcOptions.Triggers.Count == 0))
                plcOptions = globalPlc;
            def.Plc = plcOptions;

            if (plcOptions.Enabled && !string.Equals(plcOptions.Protocol, "Simulated", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"工位 {def.Id} 配置了 {plcOptions.Protocol}，当前原型仅支持 Simulated。汇川 EIP 需接入厂商通讯库后实现 IPlcClient。");
            }

            var plc = new SimulatedPlcClient(plcOptions, loggerFactory.CreateLogger<SimulatedPlcClient>());
            var state = new PlcRuntimeState();
            var accCommBase = string.IsNullOrWhiteSpace(plcOptions.AccCommBaseUrl)
                ? mesServer
                : plcOptions.AccCommBaseUrl.TrimEnd('/');
            var http = new HttpClient
            {
                BaseAddress = new Uri(accCommBase + "/"),
                Timeout = TimeSpan.FromSeconds(15)
            };
            var mes = new MesAccCommClient(http, loggerFactory.CreateLogger<MesAccCommClient>());
            var runtime = new StationRuntime(def, plc, state, mes);

            if (_byId.ContainsKey(def.Id))
                _logger.LogWarning("工位 Id 重复：{StationId}，后配置覆盖前配置。", def.Id);
            _byId[def.Id] = runtime;
            _all.Add(runtime);
        }

        var duplicateTokens = _all
            .Where(x => !string.IsNullOrWhiteSpace(x.Definition.Token))
            .GroupBy(x => x.Definition.Token)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key);
        foreach (var token in duplicateTokens)
            _logger.LogWarning("工位 Token 重复：{Token}", token);

        _logger.LogInformation("已加载 {Count} 个工位配置。", _all.Count);
    }

    public IReadOnlyList<StationRuntime> All => _all;

    public StationRuntime? FindById(string? id)
        => string.IsNullOrWhiteSpace(id) ? null : _byId.TryGetValue(id, out var station) ? station : null;

    public StationRuntime? FindByToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token)) return null;
        return _all.FirstOrDefault(x => TokenEquals(token, x.Definition.Token));
    }

    private static bool TokenEquals(string input, string expected)
    {
        if (string.IsNullOrEmpty(expected)) return false;
        var a = Encoding.UTF8.GetBytes(input);
        var b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }
}
