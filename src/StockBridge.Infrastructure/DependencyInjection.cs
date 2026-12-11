using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using OpenTelemetry.Trace;
using StockBridge.Core;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Integration;
using StockBridge.Infrastructure.Erp;
using StockBridge.Infrastructure.Notifications;
using StockBridge.Infrastructure.Persistence;
using StockBridge.Infrastructure.Processing;
using StockBridge.Infrastructure.Shopify;

namespace StockBridge.Infrastructure;

public static class DependencyInjection
{
    public static IHostApplicationBuilder AddStockBridgePersistence(this IHostApplicationBuilder builder)
    {
        var services = builder.Services;
        var connectionString = builder.Configuration.GetConnectionString(PersistenceSetup.ConnectionName)
            ?? throw new InvalidOperationException($"Connection string '{PersistenceSetup.ConnectionName}' is not configured.");

        services.AddPooledDbContextFactory<StockBridgeDbContext>(options => PersistenceSetup.Configure(options, connectionString));
        services.AddScoped(sp => sp.GetRequiredService<IDbContextFactory<StockBridgeDbContext>>().CreateDbContext());
        services.AddScoped<IStockBridgeDb>(sp => sp.GetRequiredService<StockBridgeDbContext>());

        services.AddOptions<SyncOptions>().BindConfiguration(SyncOptions.SectionName);
        services.AddSingleton<ChangeNotifier>();
        services.AddStockBridgeCore();

        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: ["ready"]);
        services.AddOpenTelemetry().WithTracing(tracing => tracing.AddNpgsql());

        return builder;
    }

    public static IHostApplicationBuilder AddStockBridgeIntegrations(this IHostApplicationBuilder builder)
    {
        var services = builder.Services;

        services.AddOptions<ShopifyOptions>()
            .BindConfiguration(ShopifyOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<ErpOptions>()
            .BindConfiguration(ErpOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<GraphQlCostBudget>();
        services.AddSingleton<ShopifyTokenProvider>();
        services.AddScoped<IShopifyClient, ShopifyAdminClient>();

        services.AddHttpClient(ShopifyHttpClients.Admin, ConfigureShopify);
        services.AddHttpClient(ShopifyHttpClients.Files, ConfigureShopify);
        services.AddHttpClient(ShopifyHttpClients.Auth, ConfigureShopify).AddStandardResilienceHandler();

        services.AddHttpClient<IErpClient, ErpClient>((sp, client) =>
            {
                var erp = sp.GetRequiredService<IOptions<ErpOptions>>().Value;
                client.BaseAddress = erp.BaseUrl;
                client.Timeout = erp.RequestTimeout;
            });

        return builder;

        static void ConfigureShopify(IServiceProvider sp, HttpClient client) =>
            client.Timeout = sp.GetRequiredService<IOptions<ShopifyOptions>>().Value.RequestTimeout;
    }

    public static IHostApplicationBuilder AddStockBridgeProcessing(this IHostApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddStockBridgeHandlers();
        services.AddSingleton<SyncTelemetry>();
        services.AddSingleton<QueueClaimer>();
        services.AddSingleton<InboxProcessor>();
        services.AddSingleton<OutboxProcessor>();
        services.AddSingleton<JobRunner>();
        services.AddSingleton<Maintenance>();
        return builder;
    }
}
