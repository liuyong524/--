using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace MES.Config;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        var b = Host.CreateApplicationBuilder();
        b.Services.AddWpfBlazorWebView();
        var baseUrl = b.Configuration["MesServerBaseUrl"] ?? "http://localhost:6000";
        b.Services.AddHttpClient<MES.UI.MesConfigClient>(c => c.BaseAddress = new Uri(baseUrl));
        Services = b.Build().Services;
        base.OnStartup(e);
        new MainWindow().Show();
    }
}
