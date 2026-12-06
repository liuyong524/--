using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using MES.Platform.Contracts;

namespace MES.UI;

/// <summary>
/// Monitor/浏览器端访问 server 的轻量 HTTP 客户端（只经 REST 调 server，不持有业务运行时）。
/// </summary>
public class MesClient
{
    private readonly HttpClient _http;

    /// <summary>server 基址（不含尾斜杠），供 SignalR/轮询拼 URL。</summary>
    public string BaseUrl { get; }

    public MesClient(HttpClient http)
    {
        _http = http;
        BaseUrl = http.BaseAddress?.ToString().TrimEnd('/') ?? "";
    }

    public async Task<bool> IsOnlineAsync()
    {
        try { return (await _http.GetAsync("/api/health")).IsSuccessStatusCode; }
        catch { return false; }
    }

    public Task<List<string>?> GetLinesAsync() =>
        _http.GetFromJsonAsync<List<string>>("/api/lines");

    public Task<LineDto?> GetLineAsync(string line) =>
        _http.GetFromJsonAsync<LineDto>($"/api/lines/{Uri.EscapeDataString(line)}");

    public async Task<List<PluginTypeDto>> GetPluginTypesAsync() =>
        await _http.GetFromJsonAsync<List<PluginTypeDto>>("/api/plugins/types") ?? new();

    /// <summary>添加工站；op 可选：定义工站时可直接关联已存在的工序。</summary>
    public Task<StationDto?> AddStationAsync(string line, string stationNo, string? scriptTypeFullName, string? op = null) =>
        _http.PostAsJsonAsync($"/api/lines/{Uri.EscapeDataString(line)}/stations",
            new { stationNo, scriptTypeFullName, op }).ContinueWith(t =>
        {
            var resp = t.Result;
            resp.EnsureSuccessStatusCode();
            return resp.Content.ReadFromJsonAsync<StationDto>().GetAwaiter().GetResult();
        });

    public async Task StartStationAsync(string line, string stationNo) =>
        (await _http.PostAsync($"/api/lines/{Uri.EscapeDataString(line)}/stations/{Uri.EscapeDataString(stationNo)}/start", null)).EnsureSuccessStatusCode();

    public async Task StopStationAsync(string line, string stationNo) =>
        (await _http.PostAsync($"/api/lines/{Uri.EscapeDataString(line)}/stations/{Uri.EscapeDataString(stationNo)}/stop", null)).EnsureSuccessStatusCode();

    /// <summary>发送 Load（机型、托盘码、零件码可选，服务端自动识别条码类型）；返回完整请求/响应记录。</summary>
    public Task<ApiCallRecord> SendLoadAsync(string stationNo, string unitSn, string? partNo = null,
        string? palletSN = null, IEnumerable<string>? componentSN = null) =>
        CallThreeStageAsync("load", stationNo, new
        {
            unitSn,
            partNo,
            palletSN,
            componentSN = componentSN?.ToArray() ?? Array.Empty<string>()
        });

    /// <summary>发送 Assemble：把零件码装配到已上料主条码；返回完整请求/响应记录。</summary>
    public Task<ApiCallRecord> SendAssembleAsync(string stationNo, string unitSn, IEnumerable<string> componentSN) =>
        CallThreeStageAsync("assemble", stationNo, new { unitSn, componentSN = componentSN.ToArray() });

    public async Task<List<StationDto>> GetRunningAsync() =>
        await _http.GetFromJsonAsync<List<StationDto>>("/api/running") ?? new();

    public Task<List<RunRecordDto>?> GetRunRecordsAsync() =>
        _http.GetFromJsonAsync<List<RunRecordDto>>("/api/runrecords");

    public Task<List<WipDto>?> GetRecentWipAsync(int take = 10) =>
        _http.GetFromJsonAsync<List<WipDto>>($"/api/wip/recent?take={take}");

    // ---- Monitor 页面 API（对齐原 ACC PGLine/PGStation/PGEventLog）----

    public async Task<MonitorLineDto?> GetMonitorLineAsync(string line, int take = 50) =>
        await _http.GetFromJsonAsync<MonitorLineDto>(
            $"/api/monitor/lines/{Uri.EscapeDataString(line)}?take={take}");

    public async Task<MonitorStationDetailDto?> GetMonitorStationAsync(string line, string stationNo, int take = 50) =>
        await _http.GetFromJsonAsync<MonitorStationDetailDto>(
            $"/api/monitor/stations/{Uri.EscapeDataString(line)}/{Uri.EscapeDataString(stationNo)}?take={take}");

    /// <summary>站点事件日志；station 可按工站过滤，level 可传 Success/Warning/Error 过滤。</summary>
    public async Task<List<MonitorLogDto>> GetStationLogsAsync(int take = 50, string? level = null, string? station = null) =>
        await _http.GetFromJsonAsync<List<MonitorLogDto>>(
            $"/api/stations/logs?take={take}{(string.IsNullOrEmpty(station) ? "" : $"&station={Uri.EscapeDataString(station)}")}{(string.IsNullOrEmpty(level) ? "" : $"&level={level}")}") ?? new();

    /// <summary>发送 Unload（可带托盘码/零件码，并选择是否要求已 Load OK）；返回完整请求/响应记录。</summary>
    public Task<ApiCallRecord> SendUnloadAsync(string stationNo, string unitSn, bool isOk,
        string? palletSN = null, IEnumerable<string>? componentSN = null, bool requireLoadOk = true) =>
        CallThreeStageAsync("unload", stationNo, new
        {
            unitSn,
            isOk,
            requireLoadOk,
            palletSN,
            componentSN = componentSN?.ToArray() ?? Array.Empty<string>()
        });

    /// <summary>
    /// 发送三阶段 REST 请求并返回完整调用记录（含请求与返回 JSON 原文），供工位上位机对接开发参考。
    /// 无论成功失败都返回记录而不抛异常；message 字段取自响应 JSON（失败时为"上料校验失败：..."等）。
    /// </summary>
    private async Task<ApiCallRecord> CallThreeStageAsync(string stage, string stationNo, object body)
    {
        var url = $"/api/stations/{Uri.EscapeDataString(stationNo)}/{stage}";
        var requestJson = JsonSerializer.Serialize(body, JsonOpts);
        var resp = await _http.PostAsJsonAsync(url, body);
        var responseJson = await resp.Content.ReadAsStringAsync();
        var message = TryGetMessage(responseJson) ?? $"HTTP {(int)resp.StatusCode}";
        return new ApiCallRecord("POST", url, requestJson, (int)resp.StatusCode, responseJson, message);
    }

    /// <summary>从响应 JSON 中提取 message 字段；非 JSON 或缺失时返回 null。</summary>
    private static string? TryGetMessage(string responseJson)
    {
        if (string.IsNullOrWhiteSpace(responseJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(responseJson);
            if (doc.RootElement.TryGetProperty("message", out var m)) return m.GetString();
        }
        catch (JsonException) { }
        return null;
    }

    /// <summary>请求/响应 JSON 序列化选项：与 PostAsJsonAsync 的 Web 默认（camelCase、忽略 null）保持一致。</summary>
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    /// <summary>查询当前工站(可选机型)的下一工站（工艺路由自动流转）。</summary>
    public async Task<string> GetNextStationAsync(string line, string stationNo, string? partNo = null)
    {
        var url = $"/api/nextstep/{Uri.EscapeDataString(line)}/{Uri.EscapeDataString(stationNo)}";
        if (!string.IsNullOrEmpty(partNo)) url += $"?partNo={Uri.EscapeDataString(partNo)}";
        var resp = await _http.GetFromJsonAsync<NextStepDto>(url);
        return resp?.NextStationNo ?? "";
    }

    /// <summary>按条码查询其机型与下一工站（任何时间查询，不依赖上/下料状态）；未找到返回空。</summary>
    public async Task<(string PartNo, string NextStationNo)> QueryNextStationAsync(string unitSn)
    {
        var resp = await _http.GetAsync($"/api/nextstep?unitSN={Uri.EscapeDataString(unitSn)}");
        if (!resp.IsSuccessStatusCode) return ("", "");
        var dto = await resp.Content.ReadFromJsonAsync<NextStepQueryDto>();
        return (dto?.PartNo ?? "", dto?.NextStationNo ?? "");
    }

    // ---- 产线级控制（Monitor 页机型选择 + 产线启动/停止）----

    /// <summary>启动产线：遍历产线全部工站运行。</summary>
    public async Task StartLineAsync(string line) =>
        (await _http.PostAsync($"/api/lines/{Uri.EscapeDataString(line)}/start", null)).EnsureSuccessStatusCode();

    /// <summary>停止产线：遍历产线全部工站停止。</summary>
    public async Task StopLineAsync(string line) =>
        (await _http.PostAsync($"/api/lines/{Uri.EscapeDataString(line)}/stop", null)).EnsureSuccessStatusCode();

    /// <summary>产线级换型：为该产线所有工站统一设置当前机型（机型须已配置工艺路线）。</summary>
    public async Task SetLinePartNoAsync(string line, string partNo) =>
        (await _http.PostAsJsonAsync($"/api/lines/{Uri.EscapeDataString(line)}/partno", new { partNo })).EnsureSuccessStatusCode();

    /// <summary>按条码查询接口响应（GET /api/nextstep?unitSN=）。</summary>
    private record NextStepQueryDto(string UnitSN, string? PartNo, string? NextStationNo);

    private record NextStepDto(string Line, string StationNo, string? PartNo, string NextStationNo);
}

/// <summary>数据库最近 WIP 数据的只读视图（反序列化时忽略 server 返回的其余字段）。</summary>
public record WipDto(string? UnitSN, string? PartNo, string? CurrentOp, int Status, DateTime? LastLoadTime, DateTime? LastUnloadTime);

/// <summary>客户端操作日志条目（如产线启动失败 404），供侧边控制台展示。</summary>
public record ClientLogInfo(string Level, string Message);

/// <summary>
/// 三阶段接口调用记录：保存完整请求/响应 JSON 原文与状态码，供工位上位机对接开发参考。
/// RequestJson/ResponseJson 与上位机实际收发报文完全一致。
/// </summary>
public record ApiCallRecord(
    string Method,
    string Url,
    string RequestJson,
    int StatusCode,
    string ResponseJson,
    string Message)
{
    /// <summary>HTTP 是否成功（2xx）。</summary>
    public bool IsSuccess => StatusCode >= 200 && StatusCode < 300;
}
