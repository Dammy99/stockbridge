using Microsoft.EntityFrameworkCore;
using MockErp.Api.Data;
using MockErp.Api.Endpoints;
using MockErp.Api.Services;
using Npgsql;
using OpenTelemetry.Trace;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var connectionString = builder.Configuration.GetConnectionString("erp")
    ?? throw new InvalidOperationException("Connection string 'erp' is not configured.");

builder.Services.AddPooledDbContextFactory<ErpDbContext>(options =>
    options.UseNpgsql(connectionString).UseSnakeCaseNamingConvention());
builder.Services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<ErpDbContext>>().CreateDbContext());
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddNpgsql());

builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<FailModeState>();
builder.Services.AddSingleton<Idempotency>();
builder.Services.AddSingleton<CatalogSeeder>();
builder.Services.AddScoped<StockLedger>();
builder.Services.AddHttpClient(StockEventPublisher.HttpClientName);
builder.Services.AddHostedService<StockEventPublisher>();
builder.Services.AddOpenApi();

var app = builder.Build();

await app.Services.GetRequiredService<CatalogSeeder>().InitializeAsync(app.Lifetime.ApplicationStopping);

app.UseMiddleware<FailModeMiddleware>();
app.MapOpenApi();
app.MapErpEndpoints();
app.MapDefaultEndpoints();

await app.RunAsync();

public partial class Program;
