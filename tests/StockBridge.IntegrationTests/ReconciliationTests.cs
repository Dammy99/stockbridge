using System.Globalization;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Domain;
using StockBridge.IntegrationTests.Infrastructure;

namespace StockBridge.IntegrationTests;

[Collection(SyncCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReconciliationTests(SyncEnvironment environment) : SyncTestBase(environment)
{
    [Fact]
    public async Task AC10_manual_change_in_shopify_is_reported_as_drift_and_reverted_by_reconciliation()
    {
        var expected = await ErpStockAsync("CWF");

        (await Env.ShopifyClient.PostAsJsonAsync("/simulate/stock", new { sku = "CWF", delta = -5 }, Ct)).EnsureSuccessStatusCode();
        await Env.Worker.SettleAsync(Ct);

        ShopifyStock("CWF").ShouldBe(expected - 5);
        var drift = await QueryAsync(db => db.StockDrifts.AsNoTracking().SingleAsync(d => d.Sku == "CWF", Ct));
        drift.IsOpen.ShouldBeTrue();
        drift.Expected.ShouldBe(expected);
        drift.Actual.ShouldBe(expected - 5);

        var run = await Env.Worker.RunJobAsync(JobKind.Reconcile, Ct);

        run.Status.ShouldBe(JobStatus.Succeeded, run.LastError);
        run.Summary.ShouldNotBeNull().ShouldContain("1 drifted");
        ShopifyStock("CWF").ShouldBe(expected);
        var resolved = await QueryAsync(db => db.StockDrifts.AsNoTracking().SingleAsync(d => d.Sku == "CWF", Ct));
        resolved.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public async Task Stock_change_caused_by_an_order_is_not_reported_as_drift()
    {
        await PlaceOrderAsync(("CWF", 2));
        await Env.Worker.SettleAsync(Ct);

        (await QueryAsync(db => db.StockDrifts.CountAsync(Ct))).ShouldBe(0);
    }

    [Fact]
    public async Task Reconciliation_recovers_orders_whose_webhooks_were_lost()
    {
        var response = await Env.ShopifyClient.PostAsJsonAsync(
            "/simulate/orders",
            new { lines = new[] { new { sku = "PHL4", quantity = 1 } }, silent = true },
            Ct);
        response.EnsureSuccessStatusCode();
        var lost = (await response.Content.ReadFromJsonAsync<PlacedOrder>(Ct))!;

        await Env.Worker.SettleAsync(Ct);
        (await ErpOrdersAsync()).ShouldBeEmpty();

        var run = await Env.Worker.RunJobAsync(JobKind.Reconcile, Ct);

        run.Status.ShouldBe(JobStatus.Succeeded, run.LastError);
        run.Summary.ShouldNotBeNull().ShouldContain("1 missed order events recovered");
        (await ErpOrdersAsync()).ShouldHaveSingleItem().ExternalId.ShouldBe(lost.Id.ToString(CultureInfo.InvariantCulture));

        var recovered = (await InboxAsync()).Single(m => m.Topic == "orders/create");
        recovered.Source.ShouldBe(MessageSource.Reconciliation);
    }
}
