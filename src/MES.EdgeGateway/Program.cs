using System.Security.Claims;
using MES.EdgeGateway.Plc;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Yarp.ReverseProxy.Configuration;

var builder = WebApplication.CreateBuilder(args);

var gateway = builder.Configuration.GetSection("Gateway");
var listenUrl = gateway["ListenUrl"] ?? "http://0.0.0.0:8080";
var mesServer = (gateway["MesServer"] ?? "http://localhost:55129").TrimEnd('/');
var mesWeb = (gateway["MesWeb"] ?? "https://localhost:7280").TrimEnd('/');

var auth = gateway.GetSection("Auth");
var cookieName = auth["CookieName"] ?? "mes_gateway_auth";
var sessionMinutes = auth.GetValue("SessionMinutes", 480);

builder.WebHost.UseUrls(listenUrl);
builder.Services.AddHttpClient();

// 多工位注册表：每个工位独立 Token、PLC 标签、触发规则与运行状态
builder.Services.AddSingleton<StationRegistry>();
builder.Services.AddHostedService<PlcHostedService>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = cookieName;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.ExpireTimeSpan = TimeSpan.FromMinutes(sessionMinutes);
        options.SlidingExpiration = true;
        options.LoginPath = "/login";
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/api") ||
                context.Request.Path.StartsWithSegments("/hubs") ||
                context.Request.Path.StartsWithSegments("/local-api"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }
            else
            {
                context.Response.Redirect("/login");
            }
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();

builder.Services.AddReverseProxy().LoadFromMemory(
    new[]
    {
        new RouteConfig
        {
            RouteId = "mes-api",
            ClusterId = "mes-server",
            Match = new RouteMatch { Path = "/api/{**catch-all}" }
        },
        new RouteConfig
        {
            RouteId = "mes-hubs",
            ClusterId = "mes-server",
            Match = new RouteMatch { Path = "/hubs/{**catch-all}" }
        },
        new RouteConfig
        {
            RouteId = "mes-web",
            ClusterId = "mes-web",
            Match = new RouteMatch { Path = "/{**catch-all}" }
        }
    },
    new[]
    {
        new ClusterConfig
        {
            ClusterId = "mes-server",
            Destinations = new Dictionary<string, DestinationConfig>
            {
                ["d1"] = new() { Address = $"{mesServer}/" }
            }
        },
        new ClusterConfig
        {
            ClusterId = "mes-web",
            Destinations = new Dictionary<string, DestinationConfig>
            {
                ["d1"] = new() { Address = $"{mesWeb}/" }
            },
            HttpClient = new HttpClientConfig { DangerousAcceptAnyServerCertificate = true }
        }
    });

var app = builder.Build();
var registry = app.Services.GetRequiredService<StationRegistry>();

var webRoot = app.Environment.WebRootPath
    ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");

app.UseAuthentication();
app.UseAuthorization();

// 从登录 Claims 解析当前工位，并注入到转发给 MES 的请求头
app.Use(async (context, next) =>
{
    if (!context.Request.Path.StartsWithSegments("/local") &&
        !context.Request.Path.StartsWithSegments("/local-api"))
    {
        var station = CurrentStation(context, registry);
        if (station is not null)
        {
            context.Request.Headers["X-MES-Line"] = station.Definition.Line;
            context.Request.Headers["X-MES-Station"] = station.Definition.StationNo;
            context.Request.Headers["X-MES-Gateway"] = "edge";
        }
    }
    await next();
});

// ---- 登录 / 退出：Token 决定当前工位 ----

app.MapGet("/login", (HttpContext context) =>
{
    if (context.User.Identity?.IsAuthenticated == true)
        return Results.Redirect("/station");
    return Results.File(Path.Combine(webRoot, "login.html"), "text/html; charset=utf-8");
}).AllowAnonymous();

app.MapPost("/login", async (HttpContext context) =>
{
    var form = await context.Request.ReadFormAsync();
    var token = form["token"].ToString();
    var station = registry.FindByToken(token);
    if (station is null)
        return Results.Redirect("/login?error=1");

    var claims = new[]
    {
        new Claim(ClaimTypes.Name, station.Definition.Name),
        new Claim("stationId", station.Definition.Id),
        new Claim("line", station.Definition.Line),
        new Claim("station", station.Definition.StationNo)
    };
    await context.SignInAsync(
        CookieAuthenticationDefaults.AuthenticationScheme,
        new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));

    return Results.Redirect("/station");
}).AllowAnonymous();

app.MapPost("/logout", async (HttpContext context) =>
{
    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect("/login");
}).RequireAuthorization();

// ---- 本地工站页面与本地 API（按当前登录工位）----

app.MapGet("/station", () =>
    Results.File(Path.Combine(webRoot, "local.html"), "text/html; charset=utf-8"))
    .RequireAuthorization();

app.MapGet("/local", () => Results.Redirect("/station"))
    .RequireAuthorization();

app.MapGet("/local-api/identity", (HttpContext context) =>
{
    var station = CurrentStation(context, registry);
    if (station is null) return Results.Unauthorized();
    return Results.Ok(new
    {
        id = station.Definition.Id,
        line = station.Definition.Line,
        stationNo = station.Definition.StationNo,
        name = station.Definition.Name,
        user = context.User.Identity?.Name ?? ""
    });
}).RequireAuthorization();

// 诊断端点：确认网关已注入工站身份请求头
app.MapGet("/local-check/headers", (HttpRequest request) => Results.Ok(new
{
    line = request.Headers["X-MES-Line"].ToString(),
    station = request.Headers["X-MES-Station"].ToString(),
    gateway = request.Headers["X-MES-Gateway"].ToString()
})).RequireAuthorization();

app.MapGet("/local-api/status", async (HttpContext context, IHttpClientFactory factory) =>
{
    var station = CurrentStation(context, registry);
    if (station is null) return Results.Unauthorized();

    var online = false;
    string? error = null;
    try
    {
        using var client = factory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(3);
        var resp = await client.GetAsync($"{mesServer}/api/health");
        online = resp.IsSuccessStatusCode;
    }
    catch (Exception ex)
    {
        error = ex.Message;
    }

    return Results.Ok(new
    {
        station = new
        {
            id = station.Definition.Id,
            line = station.Definition.Line,
            stationNo = station.Definition.StationNo,
            name = station.Definition.Name
        },
        mes = new { server = mesServer, web = mesWeb, online, error },
        plc = new
        {
            enabled = station.Definition.Plc.Enabled,
            protocol = station.Definition.Plc.Protocol,
            connected = station.Plc.IsConnected,
            status = station.State.Snapshot()
        },
        gateway = new { listenUrl, time = DateTime.Now, mode = "multi-station + reverse-proxy" }
    });
}).RequireAuthorization();

// ---- PLC 状态与模拟操作（当前登录工位）----

app.MapGet("/local-api/plc/status", (HttpContext context) =>
{
    var station = CurrentStation(context, registry);
    if (station is null) return Results.Unauthorized();
    return Results.Ok(new
    {
        stationId = station.Definition.Id,
        enabled = station.Definition.Plc.Enabled,
        protocol = station.Definition.Plc.Protocol,
        connected = station.Plc.IsConnected,
        status = station.State.Snapshot(),
        tags = station.Plc.Snapshot()
    });
}).RequireAuthorization();

app.MapPost("/local-api/plc/tag", async (HttpContext context, PlcTagWriteBody body) =>
{
    var station = CurrentStation(context, registry);
    if (station?.Plc is not SimulatedPlcClient simulated)
        return Results.BadRequest(new { message = "当前工位未启用模拟 PLC。" });
    if (string.IsNullOrWhiteSpace(body.Name))
        return Results.BadRequest(new { message = "标签名不能为空。" });

    await simulated.WriteTagAsync(body.Name, body.Value ?? "", CancellationToken.None);
    return Results.Ok(new { body.Name, body.Value });
}).RequireAuthorization();

app.MapPost("/local-api/plc/simulate-load", async (HttpContext context, PlcSimulateBody body) =>
{
    var station = CurrentStation(context, registry);
    if (station?.Plc is not SimulatedPlcClient simulated)
        return Results.BadRequest(new { message = "当前工位未启用模拟 PLC。" });

    await ApplySimulatedCodesAsync(simulated, body);
    await ResetRequestAsync(simulated, "LoadRequest");
    await simulated.WriteTagAsync("LoadAck", "0", CancellationToken.None);
    await simulated.WriteTagAsync("LoadResult", "0", CancellationToken.None);
    await simulated.WriteTagAsync("LoadErrorCode", "0", CancellationToken.None);
    await Task.Delay(300);
    await simulated.WriteTagAsync("LoadRequest", "1", CancellationToken.None);
    return Results.Ok(new { message = $"已模拟工位 {station.Definition.Id} 的 Load 请求。" });
}).RequireAuthorization();

app.MapPost("/local-api/plc/simulate-unload", async (HttpContext context, PlcSimulateBody body) =>
{
    var station = CurrentStation(context, registry);
    if (station?.Plc is not SimulatedPlcClient simulated)
        return Results.BadRequest(new { message = "当前工位未启用模拟 PLC。" });

    await ApplySimulatedCodesAsync(simulated, body);
    await ResetRequestAsync(simulated, "UnloadRequest");
    await simulated.WriteTagAsync("UnloadAck", "0", CancellationToken.None);
    await simulated.WriteTagAsync("UnloadResult", "0", CancellationToken.None);
    await simulated.WriteTagAsync("UnloadErrorCode", "0", CancellationToken.None);
    await Task.Delay(300);
    await simulated.WriteTagAsync("UnloadRequest", "1", CancellationToken.None);
    return Results.Ok(new { message = $"已模拟工位 {station.Definition.Id} 的 Unload 请求。" });
}).RequireAuthorization();

app.MapPost("/local-api/plc/reset", async (HttpContext context) =>
{
    var station = CurrentStation(context, registry);
    if (station?.Plc is not SimulatedPlcClient simulated)
        return Results.BadRequest(new { message = "当前工位未启用模拟 PLC。" });

    await ResetRequestAsync(simulated, "LoadRequest");
    await ResetRequestAsync(simulated, "UnloadRequest");
    return Results.Ok(new { message = $"已复位工位 {station.Definition.Id} 的 PLC 请求位。" });
}).RequireAuthorization();

// ---- MES 反向代理（登录后访问）----

app.MapReverseProxy().RequireAuthorization();

app.Run();

static StationRuntime? CurrentStation(HttpContext context, StationRegistry registry)
    => registry.FindById(context.User.FindFirst("stationId")?.Value);

static async Task ApplySimulatedCodesAsync(SimulatedPlcClient plc, PlcSimulateBody body)
{
    if (!string.IsNullOrWhiteSpace(body.UnitSN))
        await plc.WriteTagAsync("UnitSN", body.UnitSN, CancellationToken.None);
    if (!string.IsNullOrWhiteSpace(body.PalletSN))
        await plc.WriteTagAsync("PalletSN", body.PalletSN, CancellationToken.None);
    if (!string.IsNullOrWhiteSpace(body.ComponentSN))
        await plc.WriteTagAsync("ComponentSN", body.ComponentSN, CancellationToken.None);
}

static async Task ResetRequestAsync(SimulatedPlcClient plc, string tagName)
    => await plc.WriteTagAsync(tagName, "0", CancellationToken.None);

/// <summary>模拟 PLC 标签写入请求。</summary>
public record PlcTagWriteBody(string Name, string Value);

/// <summary>模拟 PLC Load/Unload 条码请求。</summary>
public record PlcSimulateBody(string UnitSN, string PalletSN, string? ComponentSN);
