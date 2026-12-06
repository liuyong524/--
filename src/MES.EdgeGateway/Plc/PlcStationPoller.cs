using System.Text.RegularExpressions;

namespace MES.EdgeGateway.Plc;

/// <summary>
/// 单个工位的 PLC 轮询与 Request/Ack/Result 握手。
/// Idle 等待请求位上升沿 -> 读参数标签 -> 调 ACCComm -> 写 Result/Error/Ack -> 等 PLC 复位 -> 清 Ack。
/// </summary>
public class PlcStationPoller
{
    private static readonly Regex TagPattern = new(@"\$\{([^}]+)\}", RegexOptions.Compiled);

    private readonly StationRuntime _station;
    private readonly PlcOptions _options;
    private readonly IPlcClient _plc;
    private readonly MesAccCommClient _mes;
    private readonly PlcRuntimeState _state;
    private readonly ILogger<PlcStationPoller> _logger;
    private readonly Dictionary<string, TriggerRuntime> _runtimes = new(StringComparer.OrdinalIgnoreCase);

    public PlcStationPoller(StationRuntime station, ILogger<PlcStationPoller> logger)
    {
        _station = station;
        _options = station.Definition.Plc;
        _plc = station.Plc;
        _mes = station.Mes;
        _state = station.State;
        _logger = logger;

        foreach (var trigger in _options.Triggers)
            _runtimes[trigger.Name] = new TriggerRuntime();
    }

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _state.SetState("PLC 未启用");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!_plc.IsConnected)
                {
                    await _plc.ConnectAsync(stoppingToken);
                    _state.SetConnected(true, _plc.Protocol);
                }

                await TickAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _state.SetConnected(false, _plc.Protocol);
                _state.SetState("PLC 通讯异常");
                _logger.LogError(ex, "工位 {Station} PLC 轮询异常", _station.Definition.Id);
            }

            await Task.Delay(Math.Max(50, _options.PollMs), stoppingToken);
        }
    }

    private async Task TickAsync(CancellationToken cancellationToken)
    {
        foreach (var trigger in _options.Triggers)
        {
            if (string.IsNullOrWhiteSpace(trigger.RequestTag)) continue;
            if (!_runtimes.TryGetValue(trigger.Name, out var runtime))
            {
                runtime = new TriggerRuntime();
                _runtimes[trigger.Name] = runtime;
            }

            var requestValue = await _plc.ReadTagAsync(trigger.RequestTag, cancellationToken);
            var request = ToBool(requestValue);

            switch (runtime.Phase)
            {
                case TriggerPhase.Idle:
                    if (request && !runtime.LastRequest)
                    {
                        runtime.Phase = TriggerPhase.Running;
                        _state.SetState($"执行 {trigger.Name}");
                        _logger.LogInformation("工位 {Station} PLC 触发 {Trigger}。", _station.Definition.Id, trigger.Name);

                        await ExecuteTriggerAsync(trigger, cancellationToken);

                        runtime.Phase = TriggerPhase.WaitReset;
                        _state.SetState("等待 PLC 复位请求位");
                    }
                    break;

                case TriggerPhase.WaitReset:
                    if (!request)
                    {
                        await WriteTagAsync(trigger.AckTag, "0", cancellationToken);
                        runtime.Phase = TriggerPhase.Idle;
                        _state.SetState("已复位，等待下一次触发");
                        _logger.LogInformation("工位 {Station} {Trigger} 请求位已复位。", _station.Definition.Id, trigger.Name);
                    }
                    break;
            }

            runtime.LastRequest = request;
        }
    }

    private async Task ExecuteTriggerAsync(PlcTriggerDefinition trigger, CancellationToken cancellationToken)
    {
        try
        {
            var parameters = await BuildParamsAsync(trigger, cancellationToken);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(trigger.TimeoutMs > 0 ? trigger.TimeoutMs : 5000);

            var result = await _mes.PostCommandAsync(
                trigger.Command, _station.Definition.StationNo, parameters, cts.Token);
            var ok = result.Ok;

            await WriteTagAsync(trigger.ResultTag, ok ? "1" : "0", cancellationToken);
            await WriteTagAsync(trigger.ErrorCodeTag, result.Code.ToString(), cancellationToken);
            await WriteTagAsync(trigger.AckTag, "1", cancellationToken);

            _state.RecordTrigger(trigger.Name, ok, result.Message);
            _logger.LogInformation("工位 {Station} {Trigger} 完成：{Result} {Message}",
                _station.Definition.Id, trigger.Name, ok ? "OK" : "NG", result.Message);
        }
        catch (Exception ex)
        {
            await WriteTagAsync(trigger.ResultTag, "0", cancellationToken);
            await WriteTagAsync(trigger.ErrorCodeTag, "1002", cancellationToken);
            await WriteTagAsync(trigger.AckTag, "1", cancellationToken);
            _state.RecordError(trigger.Name, ex.Message);
            _logger.LogError(ex, "工位 {Station} {Trigger} 执行失败", _station.Definition.Id, trigger.Name);
        }
    }

    private async Task<Dictionary<string, string>> BuildParamsAsync(
        PlcTriggerDefinition trigger, CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, template) in trigger.Params)
        {
            var value = template ?? "";
            foreach (Match match in TagPattern.Matches(value))
            {
                var tagName = match.Groups[1].Value;
                var tagValue = await _plc.ReadTagAsync(tagName, cancellationToken);
                value = value.Replace(match.Value, tagValue, StringComparison.Ordinal);
            }
            result[key] = value;
        }
        return result;
    }

    private async Task WriteTagAsync(string tagName, string value, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(tagName)) return;
        try
        {
            await _plc.WriteTagAsync(tagName, value, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "工位 {Station} 写 PLC 标签 {Tag}={Value} 失败",
                _station.Definition.Id, tagName, value);
        }
    }

    private static bool ToBool(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (bool.TryParse(value, out var b)) return b;
        if (long.TryParse(value, out var n)) return n != 0;
        return value.Equals("on", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    private enum TriggerPhase
    {
        Idle,
        Running,
        WaitReset
    }

    private sealed class TriggerRuntime
    {
        public TriggerPhase Phase { get; set; } = TriggerPhase.Idle;
        public bool LastRequest { get; set; }
    }
}
