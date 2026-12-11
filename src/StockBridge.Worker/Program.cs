using StockBridge.Infrastructure;
using StockBridge.Worker.Services;

var builder = WebApplication.CreateBuilder(args);

// Outbound calls are retried by the outbox with idempotency keys, so HTTP-level retries stay off.
builder.AddServiceDefaults(useStandardResilience: false);
builder.AddStockBridgePersistence();
builder.AddStockBridgeIntegrations();
builder.AddStockBridgeProcessing();

builder.Services.AddSingleton<SchemaGate>();
builder.Services.AddHostedService<InboxWorker>();
builder.Services.AddHostedService<OutboxWorker>();
builder.Services.AddHostedService<JobWorker>();
builder.Services.AddHostedService<SchedulerWorker>();
builder.Services.AddHostedService<WebhookRegistration>();

var app = builder.Build();

app.MapDefaultEndpoints();

await app.RunAsync();

public partial class Program;
