using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Domain;
using StockBridge.IntegrationTests.Infrastructure;

namespace StockBridge.IntegrationTests;

[Collection(SyncCollection.Name)]
[Trait("Category", "Integration")]
public sealed class StockSyncTests(SyncEnvironment environment) : SyncTestBase(environment)
{
    [Fact]
    public async Task AC2_erp_stock_change_reaches_shopify()
    {
        await SetErpStockAsync("PHL4", 73);
        await Env.Worker.SettleAsync(Ct);

        ShopifyStock("PHL4").ShouldBe(73);

        var state = await QueryAsync(db => db.StockStates.AsNoTracking().SingleAsync(s => s.Sku == "PHL4", Ct));
        state.ErpAvailable.ShouldBe(73);
        state.ShopifyAvailable.ShouldBe(73);
        state.ExpectedShopifyAvailable.ShouldBe(73);
    }

    [Fact]
    public async Task AC11_order_landing_between_read_and_write_ends_with_correct_stock()
    {
        var hidden = await PlaceOrderAsync(silent: true, ("ECS", 2));

        await SetErpStockAsync("ECS", 30);
        var mismatchSeen = await RunUntilAsync(async () =>
            (await OutboxAsync()).Any(m => m.Type == "shopify.push-stock" && m.Attempts > 1));
        mismatchSeen.ShouldBeTrue("the first write must fail the compare-and-set check");

        (await Env.ShopifyClient.PostAsync($"/simulate/orders/{hidden.Id}/deliver", null, Ct)).EnsureSuccessStatusCode();
        await Env.Worker.SettleAsync(Ct);

        (await ErpStockAsync("ECS")).ShouldBe(28);
        ShopifyStock("ECS").ShouldBe(28);
        (await QueryAsync(db => db.Reservations.CountAsync(Ct))).ShouldBe(0);
    }

    [Fact]
    public async Task Duplicate_skus_are_flagged_and_never_written()
    {
        var mappings = await QueryAsync(db => db.ProductMappings.AsNoTracking().Where(m => m.Sku == "GTP-PAIR").ToListAsync(Ct));
        mappings.Count.ShouldBe(2);
        mappings.ShouldAllBe(m => !m.IsSyncable && m.Issue == ProductMapping.DuplicateSkuIssue);

        var before = ShopifyStock("GTP-PAIR");
        await SetErpStockAsync("GTP-PAIR", before + 50);
        await Env.Worker.SettleAsync(Ct);

        ShopifyStock("GTP-PAIR").ShouldBe(before);
    }

    private async Task SetErpStockAsync(string sku, int available) =>
        (await Env.ErpClient.PutAsJsonAsync($"/api/stock/{sku}", new { available }, Ct)).EnsureSuccessStatusCode();

    private async Task<PlacedOrder> PlaceOrderAsync(bool silent, params (string Sku, int Quantity)[] lines)
    {
        var response = await Env.ShopifyClient.PostAsJsonAsync(
            "/simulate/orders",
            new { lines = lines.Select(l => new { sku = l.Sku, quantity = l.Quantity }), silent },
            Ct);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PlacedOrder>(Ct))!;
    }
}
