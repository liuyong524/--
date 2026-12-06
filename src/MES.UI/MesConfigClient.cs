using System.Net.Http;
using System.Net.Http.Json;
using MES.Platform.Contracts;

namespace MES.UI;

/// <summary>
/// Config/浏览器端访问 server 的轻量 HTTP 客户端（只经 REST 调 server，不持有业务运行时）。
/// </summary>
public class MesConfigClient
{
    private readonly HttpClient _http;

    public MesConfigClient(HttpClient http) => _http = http;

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

    public async Task AddLineAsync(string line)
    {
        var resp = await _http.PostAsJsonAsync("/api/lines", new { line });
        resp.EnsureSuccessStatusCode();
    }

    /// <summary>添加工站；op 可选：定义工站时可直接关联已存在的工序。</summary>
    public async Task AddStationAsync(string line, string stationNo, string? scriptTypeFullName, string? op = null)
    {
        var resp = await _http.PostAsJsonAsync($"/api/lines/{Uri.EscapeDataString(line)}/stations",
            new { stationNo, scriptTypeFullName, op });
        resp.EnsureSuccessStatusCode();
    }

    public async Task<List<StationDto>> GetRunningAsync() =>
        await _http.GetFromJsonAsync<List<StationDto>>("/api/running") ?? new();

    public async Task StartStationAsync(string line, string stationNo) =>
        (await _http.PostAsync($"/api/lines/{Uri.EscapeDataString(line)}/stations/{Uri.EscapeDataString(stationNo)}/start", null)).EnsureSuccessStatusCode();

    public async Task StopStationAsync(string line, string stationNo) =>
        (await _http.PostAsync($"/api/lines/{Uri.EscapeDataString(line)}/stations/{Uri.EscapeDataString(stationNo)}/stop", null)).EnsureSuccessStatusCode();

    // ---- 工艺路由配置 API（对齐原 ACC acc_* 路由表）----

    /// <summary>某产线的全部路由配置概览（工序/工站/工站挂载/机型路线/工艺路线/线体段）。</summary>
    public async Task<RoutingOverviewDto?> GetRoutingOverviewAsync(string line) =>
        await _http.GetFromJsonAsync<RoutingOverviewDto>($"/api/routing/{Uri.EscapeDataString(line)}");

    public async Task SaveOpAsync(string line, string op, string description, int sequence)
    {
        var resp = await _http.PostAsJsonAsync($"/api/routing/{Uri.EscapeDataString(line)}/ops",
            new { op, description, sequence });
        resp.EnsureSuccessStatusCode();
    }

    public async Task DeleteOpAsync(string line, string op)
    {
        var resp = await _http.DeleteAsync($"/api/routing/{Uri.EscapeDataString(line)}/ops/{Uri.EscapeDataString(op)}");
        resp.EnsureSuccessStatusCode();
    }

    /// <summary>工站挂载工序（StationOpCfg）。</summary>
    public async Task AssignStationOpAsync(string line, string stationNo, string op)
    {
        var resp = await _http.PostAsJsonAsync($"/api/routing/{Uri.EscapeDataString(line)}/station-op",
            new { stationNo, op });
        resp.EnsureSuccessStatusCode();
    }

    public async Task SavePartRouteAsync(string line, string partNo, string routeName)
    {
        var resp = await _http.PostAsJsonAsync($"/api/routing/{Uri.EscapeDataString(line)}/part-routes",
            new { partNo, routeName });
        resp.EnsureSuccessStatusCode();
    }

    public async Task DeletePartRouteAsync(string line, string partNo)
    {
        var resp = await _http.DeleteAsync($"/api/routing/{Uri.EscapeDataString(line)}/part-routes/{Uri.EscapeDataString(partNo)}");
        resp.EnsureSuccessStatusCode();
    }

    /// <summary>保存工艺路线（定义 + 全量步骤替换）。</summary>
    public async Task SaveRouteAsync(string line, string routeName, string rev, List<RoutingStepBody> steps)
    {
        var resp = await _http.PostAsJsonAsync($"/api/routing/{Uri.EscapeDataString(line)}/routes",
            new { routeName, rev, steps });
        resp.EnsureSuccessStatusCode();
    }

    public async Task DeleteRouteAsync(string line, string routeName)
    {
        var resp = await _http.DeleteAsync($"/api/routing/{Uri.EscapeDataString(line)}/routes/{Uri.EscapeDataString(routeName)}");
        resp.EnsureSuccessStatusCode();
    }

    public async Task SaveSegmentAsync(string line, string segmentCode, string segmentName)
    {
        var resp = await _http.PostAsJsonAsync($"/api/routing/{Uri.EscapeDataString(line)}/segments",
            new { segmentCode, segmentName });
        resp.EnsureSuccessStatusCode();
    }

    public async Task DeleteSegmentAsync(string line, string segmentCode)
    {
        var resp = await _http.DeleteAsync($"/api/routing/{Uri.EscapeDataString(line)}/segments/{Uri.EscapeDataString(segmentCode)}");
        resp.EnsureSuccessStatusCode();
    }

    // ---- 机型条码定义：产品主码 / 托盘码 / 零件码 ----

    /// <summary>读取某机型的产品主码、托盘码与零件码定义。</summary>
    public async Task<List<PartCodeDto>> GetPartCodesAsync(string line, string partNo) =>
        await _http.GetFromJsonAsync<List<PartCodeDto>>(
            $"/api/part-codes/{Uri.EscapeDataString(line)}/{Uri.EscapeDataString(partNo)}") ?? new();

    /// <summary>整体保存某机型的码定义（主码 1 条、托盘码 0/1 条、零件码多条）。</summary>
    public async Task SavePartCodesAsync(string line, string partNo, List<PartCodeDto> codes)
    {
        var resp = await _http.PostAsJsonAsync(
            $"/api/part-codes/{Uri.EscapeDataString(line)}/{Uri.EscapeDataString(partNo)}",
            new { codes = codes.Select(c => new { c.CodeType, c.Name, c.Pattern, c.Required }) });
        resp.EnsureSuccessStatusCode();
    }

    // ---- 只读脚本浏览 ----

    /// <summary>列出可浏览的脚本源码文件。</summary>
    public async Task<List<ScriptFileDto>> GetScriptsAsync() =>
        await _http.GetFromJsonAsync<List<ScriptFileDto>>("/api/scripts") ?? new();

    /// <summary>读取指定脚本文件内容。</summary>
    public Task<ScriptContentDto?> GetScriptContentAsync(string category, string fileName) =>
        _http.GetFromJsonAsync<ScriptContentDto>(
            $"/api/scripts/{Uri.EscapeDataString(category)}/{Uri.EscapeDataString(fileName)}");
}

/// <summary>工艺路由配置概览（server /api/routing/{line} 返回）。</summary>
public record RoutingOverviewDto(
    string Line,
    List<OpDto> Ops,
    List<StationDto> Stations,
    List<StationOpDto> StationOps,
    List<PartRouteDto> PartRoutes,
    List<LineRoutingDto> Routings,
    List<LineSegmentDto> Segments);

/// <summary>工艺路线步骤请求体（对齐 server RoutingApi.RoutingStepBody）。</summary>
public record RoutingStepBody(string Op, string? PreOp, string? NextOp, string? Description, int Status, bool Enable, string? SegmentCode);
