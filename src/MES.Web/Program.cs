using MES.Web.Components;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;

var builder = WebApplication.CreateBuilder(args);

// 使用 --no-launch-profile 运行时环境为 Production，不会自动加载静态 Web 资源清单，
// 导致 RCL 的 _content/*（如 MES.UI/mes-ui.css）与 scoped CSS 打包（MES.Web.styles.css）404。
// 显式启用，保证任意启动方式下样式/静态资源都能正常提供。
StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// Interactive Server 依赖 antiforgery / DataProtection；将密钥持久化到可写的应用内容根目录下，
// 避免在某些受限环境中默认的 %LOCALAPPDATA%\ASP.NET\DataProtection-Keys 目录不可写。
var keysDir = Path.Combine(builder.Environment.ContentRootPath, "keys");
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(keysDir))
    .SetApplicationName("mes");

// 瘦浏览器端：本进程不持有业务运行时/DB，仅经 REST + SignalR 访问 MES.Server。
var baseUrl = builder.Configuration["MesServerBaseUrl"] ?? "http://localhost:6000";
builder.Services.AddHttpClient<MES.UI.MesClient>(c => c.BaseAddress = new Uri(baseUrl));
builder.Services.AddHttpClient<MES.UI.MesConfigClient>(c => c.BaseAddress = new Uri(baseUrl));

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();