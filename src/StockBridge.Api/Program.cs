using System.Text.Json.Serialization;
using Scalar.AspNetCore;
using StockBridge.Api;
using StockBridge.Api.Auth;
using StockBridge.Api.Components;
using StockBridge.Api.Dashboard;
using StockBridge.Api.Endpoints;
using StockBridge.Api.Webhooks;
using StockBridge.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddStockBridgePersistence();

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOptions<WebhookOptions>().Configure<IConfiguration>(WebhookOptions.Bind);
builder.Services.AddSingleton<InboxWriter>();

builder.Services.AddDashboardAuth();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddSingleton<DashboardQueries>();
builder.Services.AddSingleton<DashboardActions>();
builder.Services.AddSingleton<LiveUpdates>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<LiveUpdates>());

builder.Services.AddOptions<DemoOptions>().BindConfiguration(DemoOptions.SectionName);
builder.Services.AddSingleton<DemoClient>();
builder.Services.AddHttpClient(DemoClient.SimulatorClient, (sp, client) =>
    client.BaseAddress = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DemoOptions>>().Value.SimulatorUrl);
builder.Services.AddHttpClient(DemoClient.ErpClient, (sp, client) =>
    client.BaseAddress = sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<DemoOptions>>().Value.ErpUrl);

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    await DatabaseMigrator.MigrateAsync(app.Services, app.Lifetime.ApplicationStopping);
}

app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapOpenApi().AllowAnonymous();
app.MapScalarApiReference().AllowAnonymous();
app.MapWebhooks();
app.MapDashboardAuth();
app.MapStockBridgeApi();
app.MapDefaultEndpoints();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

await app.RunAsync();

public partial class Program;
