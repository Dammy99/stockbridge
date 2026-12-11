using Microsoft.Extensions.DependencyInjection;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Messaging;
using StockBridge.IntegrationTests.Infrastructure;
using StockBridge.Simulator.Shop;

namespace StockBridge.IntegrationTests;

[Collection(SyncCollection.Name)]
[Trait("Category", "Integration")]
public sealed class LiveModeTests(SyncEnvironment environment) : SyncTestBase(environment)
{
    [Fact]
    public async Task Webhook_registration_creates_missing_subscriptions_once()
    {
        var callback = new Uri("https://stockbridge.example.com/webhooks/shopify");

        await using var scope = Env.Worker.Services.CreateAsyncScope();
        var shopify = scope.ServiceProvider.GetRequiredService<IShopifyClient>();

        var first = await shopify.EnsureWebhooksAsync(callback, Topics.ShopifyWebhookTopics, Ct);
        var second = await shopify.EnsureWebhooksAsync(callback, Topics.ShopifyWebhookTopics, Ct);

        first.ShouldBe(["ORDERS_CREATE", "ORDERS_CANCELLED", "PRODUCTS_UPDATE", "INVENTORY_LEVELS_UPDATE"], ignoreOrder: true);
        second.ShouldBeEmpty();

        var subscriptions = Env.Shopify.Services.GetRequiredService<ShopState>().Subscriptions;
        subscriptions.Count.ShouldBe(4);
        subscriptions.ShouldAllBe(s => s.Uri == callback.ToString());
    }

    [Fact]
    public async Task Expired_token_is_refreshed_once_and_the_call_succeeds()
    {
        Env.Shopify.Services.GetRequiredService<ShopState>().Reset();

        await using var scope = Env.Worker.Services.CreateAsyncScope();
        var shopify = scope.ServiceProvider.GetRequiredService<IShopifyClient>();
        var available = await shopify.GetAvailableAsync(9100000016, Ct);

        available.ShouldNotBeNull();
    }
}
