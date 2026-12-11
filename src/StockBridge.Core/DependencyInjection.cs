using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StockBridge.Core.Catalog;
using StockBridge.Core.Handlers;
using StockBridge.Core.Jobs;
using StockBridge.Core.Messaging;
using StockBridge.Core.Processing;
using StockBridge.Core.Stock;

namespace StockBridge.Core;

public static class DependencyInjection
{
    public static IServiceCollection AddStockBridgeCore(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<RetryPolicy>();

        services.AddScoped<SyncQueue>();
        services.AddScoped<StockService>();
        services.AddScoped<MappingService>();

        return services;
    }

    public static IServiceCollection AddStockBridgeHandlers(this IServiceCollection services)
    {
        services.AddScoped<CatalogExport>();

        services.AddScoped<IInboxHandler, OrderCreatedHandler>();
        services.AddScoped<IInboxHandler, OrderCancelledHandler>();
        services.AddScoped<IInboxHandler, ProductUpdatedHandler>();
        services.AddScoped<IInboxHandler, InventoryLevelUpdatedHandler>();
        services.AddScoped<IInboxHandler, ErpStockChangedHandler>();
        services.AddScoped<IInboxHandler, StockDriftCheckHandler>();

        services.AddScoped<IOutboxHandler, CreateErpOrderHandler>();
        services.AddScoped<IOutboxHandler, CancelErpOrderHandler>();
        services.AddScoped<IOutboxHandler, PushStockHandler>();

        services.AddScoped<IJob, ImportCatalogJob>();
        services.AddScoped<IJob, ReconcileJob>();

        return services;
    }
}
