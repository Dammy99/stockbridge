using Scalar.AspNetCore;
using StockBridge.Api;
using StockBridge.Api.Webhooks;
using StockBridge.Infrastructure;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddStockBridgePersistence();

builder.Services.AddOptions<WebhookOptions>().Configure<IConfiguration>(WebhookOptions.Bind);
builder.Services.AddSingleton<InboxWriter>();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    await DatabaseMigrator.MigrateAsync(app.Services, app.Lifetime.ApplicationStopping);
}

app.MapOpenApi();
app.MapScalarApiReference();
app.MapWebhooks();
app.MapDefaultEndpoints();

await app.RunAsync();

public partial class Program;
