using StockBridge.Simulator.Endpoints;
using StockBridge.Simulator.Shop;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddOptions<SimulatorOptions>().BindConfiguration(SimulatorOptions.SectionName);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ShopState>();
builder.Services.AddSingleton<ShopOperations>();
builder.Services.AddSingleton<AdminGraphQl>();
builder.Services.AddSingleton<BurstRunner>();
builder.Services.AddSingleton<WebhookSender>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<WebhookSender>());
builder.Services.AddHttpClient(WebhookSender.HttpClientName);

var app = builder.Build();

app.Services.GetRequiredService<ShopState>().Reset();

app.MapGet("/", () => Results.Ok(new { name = "StockBridge Shopify simulator", docs = "/simulate/state" }));
app.MapShopifyAdminApi();
app.MapSimulation();
app.MapDefaultEndpoints();

await app.RunAsync();

public partial class Program;
