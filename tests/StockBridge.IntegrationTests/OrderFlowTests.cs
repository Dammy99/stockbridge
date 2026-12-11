using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MockErp.Api.Data;
using StockBridge.Core.Domain;
using StockBridge.IntegrationTests.Infrastructure;
using StockBridge.Simulator.Shop;

namespace StockBridge.IntegrationTests;

[Collection(SyncCollection.Name)]
[Trait("Category", "Integration")]
public sealed class OrderFlowTests(SyncEnvironment environment) : SyncTestBase(environment)
{
    [Fact]
    public async Task AC1_new_order_reaches_the_erp_and_stock_stays_consistent()
    {
        var stoveBefore = await ErpStockAsync("ECS");
        var packBefore = await ErpStockAsync("RDP22-BLACK");
        ShopifyStock("ECS").ShouldBe(stoveBefore);

        var order = await PlaceOrderAsync(("ECS", 2), ("RDP22-BLACK", 1));
        await Env.Worker.SettleAsync(Ct);

        var erpOrder = (await ErpOrdersAsync()).ShouldHaveSingleItem();
        erpOrder.ExternalId.ShouldBe(order.Id.ToString(CultureInfo.InvariantCulture));
        erpOrder.Lines.Count.ShouldBe(2);

        (await ErpStockAsync("ECS")).ShouldBe(stoveBefore - 2);
        (await ErpStockAsync("RDP22-BLACK")).ShouldBe(packBefore - 1);
        ShopifyStock("ECS").ShouldBe(stoveBefore - 2);
        ShopifyStock("RDP22-BLACK").ShouldBe(packBefore - 1);

        var synced = await QueryAsync(db => db.Orders.AsNoTracking().SingleAsync(o => o.ShopifyOrderId == order.Id, Ct));
        synced.Status.ShouldBe(OrderSyncStatus.SentToErp);
        synced.ErpOrderId.ShouldBe(erpOrder.Id);

        (await QueryAsync(db => db.Reservations.CountAsync(Ct))).ShouldBe(0);
        await ShouldHaveNoDeadLettersAsync();
    }

    [Fact]
    public async Task AC7_cancelled_order_is_cancelled_in_the_erp_and_stock_is_restored()
    {
        var before = await ErpStockAsync("ECS");
        var order = await PlaceOrderAsync(("ECS", 3));
        await Env.Worker.SettleAsync(Ct);

        await CancelOrderAsync(order.Id);
        await Env.Worker.SettleAsync(Ct);

        (await ErpOrdersAsync()).ShouldHaveSingleItem().Status.ShouldBe(SalesOrderStatus.Cancelled);
        (await ErpStockAsync("ECS")).ShouldBe(before);
        ShopifyStock("ECS").ShouldBe(before);

        var synced = await QueryAsync(db => db.Orders.AsNoTracking().SingleAsync(o => o.ShopifyOrderId == order.Id, Ct));
        synced.Status.ShouldBe(OrderSyncStatus.Cancelled);
        (await QueryAsync(db => db.Reservations.CountAsync(Ct))).ShouldBe(0);
        await ShouldHaveNoDeadLettersAsync();
    }

    [Fact]
    public async Task AC3_duplicate_delivery_is_processed_once()
    {
        await PlaceOrderAsync(("ECS", 1));
        await Env.Worker.SettleAsync(Ct);
        var before = await InboxAsync();

        (await Env.ShopifyClient.PostAsync("/simulate/duplicate", null, Ct)).EnsureSuccessStatusCode();
        await Env.Worker.SettleAsync(Ct);

        var after = await InboxAsync();
        after.Count.ShouldBe(before.Count);
        after.Sum(m => m.DuplicateCount).ShouldBe(1);
        (await ErpOrdersAsync()).Count.ShouldBe(1);
    }

    [Fact]
    public async Task AC4_webhook_with_wrong_signature_is_rejected_and_not_stored()
    {
        await PlaceOrderAsync(("ECS", 1));
        await Env.Worker.SettleAsync(Ct);
        var before = (await InboxAsync()).Count;

        (await Env.ShopifyClient.PostAsync("/simulate/bad-signature", null, Ct)).EnsureSuccessStatusCode();
        await Env.Worker.SettleAsync(Ct);

        var sender = Env.Shopify.Services.GetRequiredService<WebhookSender>();
        sender.History.First(d => !d.ValidSignature).StatusCode.ShouldBe(401);
        (await InboxAsync()).Count.ShouldBe(before);
    }

    [Fact]
    public async Task AC5_orders_wait_while_the_erp_is_down_and_arrive_exactly_once()
    {
        await Env.SetErpModeAsync("Unavailable", Ct);
        var skus = new[] { "ECS", "RDP22-BLACK", "RDP22-OLIVE", "PHL4", "CWF", "SSJ-M", "TRS-42", "CMB-L", "NFH-M", "TIB75-STEEL" };
        var placed = new List<PlacedOrder>();
        foreach (var sku in skus)
        {
            placed.Add(await PlaceOrderAsync((sku, 1)));
        }

        await Env.Worker.RunForAsync(TimeSpan.FromSeconds(2), Ct);

        (await ErpOrdersAsync()).ShouldBeEmpty();
        var waiting = (await OutboxAsync()).Where(m => m.Type == "erp.create-order").ToList();
        waiting.Count.ShouldBe(10);
        waiting.ShouldAllBe(m => m.Status != MessageStatus.Done);
        waiting.ShouldContain(m => m.Attempts > 1);

        await Env.SetErpModeAsync("Off", Ct);
        await Env.Worker.SettleAsync(Ct);

        var erpOrders = await ErpOrdersAsync();
        erpOrders.Count.ShouldBe(10);
        erpOrders.Select(o => o.ExternalId).ShouldBe(placed.Select(o => o.Id.ToString(CultureInfo.InvariantCulture)), ignoreOrder: true);
        await ShouldHaveNoDeadLettersAsync();
    }

    [Fact]
    public async Task AC9_cancel_delivered_before_its_create_ends_cancelled()
    {
        var response = await Env.ShopifyClient.PostAsync("/simulate/orders/out-of-order", null, Ct);
        response.EnsureSuccessStatusCode();
        await Env.Worker.SettleAsync(Ct);

        var order = await QueryAsync(db => db.Orders.AsNoTracking().SingleAsync(Ct));
        order.Status.ShouldBe(OrderSyncStatus.Cancelled);
        (await ErpOrdersAsync()).ShouldHaveSingleItem().Status.ShouldBe(SalesOrderStatus.Cancelled);

        var cancel = (await InboxAsync()).Single(m => m.Topic == "orders/cancelled");
        cancel.Attempts.ShouldBeGreaterThan(1);
        await ShouldHaveNoDeadLettersAsync();
    }

    [Fact]
    public async Task AC12_erp_timeouts_do_not_create_duplicate_orders()
    {
        await Env.SetErpModeAsync("Timeout", Ct);
        var first = await PlaceOrderAsync(("ECS", 1));
        var second = await PlaceOrderAsync(("PHL4", 1));

        await Env.Worker.RunForAsync(TimeSpan.FromSeconds(5), Ct);
        await Env.SetErpModeAsync("Off", Ct);
        await Env.Worker.SettleAsync(Ct);

        var erpOrders = await ErpOrdersAsync();
        erpOrders.Count.ShouldBe(2);
        erpOrders.Select(o => o.ExternalId).ShouldBe(
            [first.Id.ToString(CultureInfo.InvariantCulture), second.Id.ToString(CultureInfo.InvariantCulture)],
            ignoreOrder: true);

        var creates = (await OutboxAsync()).Where(m => m.Type == "erp.create-order").ToList();
        creates.ShouldAllBe(m => m.Status == MessageStatus.Done);
        creates.ShouldContain(m => m.Attempts > 1);
    }

    private async Task ShouldHaveNoDeadLettersAsync()
    {
        var inbox = (await InboxAsync()).Where(m => m.Status == MessageStatus.DeadLettered).ToList();
        var outbox = (await OutboxAsync()).Where(m => m.Status == MessageStatus.DeadLettered).ToList();
        inbox.ShouldBeEmpty(Describe(inbox.Select(m => new { m.Topic, m.LastError })));
        outbox.ShouldBeEmpty(Describe(outbox.Select(m => new { m.Type, m.LastError })));
    }
}
