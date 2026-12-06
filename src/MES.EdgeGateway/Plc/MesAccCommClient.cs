using System.Net.Http.Json;
using System.Text.Json;

namespace MES.EdgeGateway.Plc;

/// <summary>ACCComm 同步调用结果。</summary>
public record AccCommResult(int Code, string Message)
{
    public bool Ok => Code == 0;
}

/// <summary>
/// ACCComm 同步客户端：调用 /api/comm/{command}，按 rtnCode 判断执行结果。
/// 适合 PLC 请求/应答握手，因为同步返回最终执行结果。
/// </summary>
public class MesAccCommClient
{
    private readonly HttpClient _http;
    private readonly ILogger<MesAccCommClient> _logger;

    public MesAccCommClient(HttpClient http, ILogger<MesAccCommClient> logger)
    {
        _http = http;
        _logger = logger;
    }

    public async Task<AccCommResult> PostCommandAsync(
        string command,
        string stationNo,
        Dictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        try
        {
            using var resp = await _http.PostAsJsonAsync(
                $"/api/comm/{command}", new { stationNo, @params = parameters }, cancellationToken);
            var text = await resp.Content.ReadAsStringAsync(cancellationToken);
            var code = (int)resp.StatusCode;
            var message = text;

            if (!string.IsNullOrWhiteSpace(text))
            {
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("rtnCode", out var codeEl) && codeEl.TryGetInt32(out var rtnCode))
                        code = rtnCode;
                    if (root.TryGetProperty("rtnMsg", out var msgEl))
                        message = msgEl.GetString() ?? "";
                }
                catch (JsonException)
                {
                    // 非 JSON 响应保留原文
                }
            }

            _logger.LogInformation("ACCComm {Command} 返回 rtnCode={Code} msg={Message}", command, code, message);
            return new AccCommResult(code, message);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "调用 ACCComm {Command} 失败", command);
            return new AccCommResult(1001, ex.Message);
        }
    }
}
