using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MockErp.Api.Data;
using StockBridge.Core.Domain;
using StockBridge.Simulator.Shop;

namespace StockBridge.IntegrationTests.Infrastructure;

public abstract class SyncTestBase(SyncEnvironment environment) : IAsyncLifetime
{
    protected SyncEnvironment Env { get; } = environment;

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public virtual async ValueTask InitializeAsync() => await Env.ResetAsync(Ct);

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    protected async Task<PlacedOrder> PlaceOrderAsync(params (string Sku, int Quantity)[] lines)
    {
        var response = await Env.ShopifyClient.PostAsJsonAsync(
            "/simulate/orders",
            new { lines = lines.Select(l => new { sku = l.Sku, quantity = l.Quantity }) },
            Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlacedOrder>(Ct))!;
    }

    protected async Task CancelOrderAsync(long orderId) =>
        (await Env.ShopifyClient.PostAsync($"/simulate/orders/{orderId}/cancel", null, Ct)).EnsureSuccessStatusCode();

    protected async Task<int> ErpStockAsync(string sku)
    {
        await using var db = Env.CreateErpDb();
        return (await db.Stock.AsNoTracking().FirstAsync(s => s.Sku == sku, Ct)).Available;
    }

    protected async Task<List<SalesOrder>> ErpOrdersAsync()
    {
        await using var db = Env.CreateErpDb();
        return await db.Orders.AsNoTracking().ToListAsync(Ct);
    }

    protected int ShopifyStock(string sku) =>
        Env.Shopify.Services.GetRequiredService<ShopState>().FindBySku(sku)!.Available;

    protected async Task<T> QueryAsync<T>(Func<StockBridge.Infrastructure.Persistence.StockBridgeDbContext, Task<T>> query)
    {
        await using var db = Env.CreateDb();
        return await query(db);
    }

    protected Task<List<InboxMessage>> InboxAsync() =>
        QueryAsync(db => db.InboxMessages.AsNoTracking().OrderBy(m => m.Id).ToListAsync(Ct));

    protected Task<List<OutboxMessage>> OutboxAsync() =>
        QueryAsync(db => db.OutboxMessages.AsNoTracking().OrderBy(m => m.Id).ToListAsync(Ct));

    protected async Task<bool> RunUntilAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Env.Worker.RunForAsync(TimeSpan.FromMilliseconds(100), Ct);
            if (await condition())
            {
                return true;
            }
        }

        return false;
    }

    protected static string Describe<T>(IEnumerable<T> items) =>
        JsonSerializer.Serialize(items, new JsonSerializerOptions { WriteIndented = true });
}

public sealed record PlacedOrder(long Id, string Name, decimal Total, DateTimeOffset? CancelledAt);
