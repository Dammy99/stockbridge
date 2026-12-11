using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace StockBridge.E2ETests;

[Trait("Category", "E2E")]
public sealed class StackTests
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(8);
    private static readonly TimeSpan FlowTimeout = TimeSpan.FromMinutes(1);

    [Fact]
    public async Task Order_placed_in_shopify_reaches_the_erp_through_the_whole_stack()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.StockBridge_AppHost>(ct);
        builder.Services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning));
        builder.Services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());

        await using var app = await builder.BuildAsync(ct);
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(ct);
        startup.CancelAfter(StartupTimeout);
        await app.StartAsync(startup.Token);

        foreach (var resource in new[] { "api", "simulator", "mock-erp" })
        {
            await app.ResourceNotifications.WaitForResourceHealthyAsync(resource, startup.Token);
        }

        using var shopify = app.CreateHttpClient("simulator");
        using var erp = app.CreateHttpClient("mock-erp");

        var stockBefore = await ErpAvailableAsync(erp, "PHL4", ct);
        var response = await shopify.PostAsJsonAsync("/simulate/orders", new { lines = new[] { new { sku = "PHL4", quantity = 2 } } }, ct);
        response.EnsureSuccessStatusCode();
        var order = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        var externalId = order.GetProperty("id").GetInt64().ToString(CultureInfo.InvariantCulture);

        var reached = await EventuallyAsync(async () =>
        {
            var orders = await erp.GetFromJsonAsync<JsonElement>("/api/orders", ct);
            return orders.EnumerateArray().Any(o => o.GetProperty("externalId").GetString() == externalId);
        }, ct);

        reached.ShouldBeTrue("the order should reach the mock ERP");
        var stockAfter = await ErpAvailableAsync(erp, "PHL4", ct);
        stockAfter.ShouldBe(stockBefore - 2, $"before {stockBefore}, after {stockAfter}, orders {await erp.GetStringAsync("/api/orders", ct)}");

        var shopifyInSync = await EventuallyAsync(async () =>
        {
            var state = await shopify.GetFromJsonAsync<JsonElement>("/simulate/state", ct);
            var variant = state.GetProperty("variants").EnumerateArray().First(v => v.GetProperty("sku").GetString() == "PHL4");
            return variant.GetProperty("available").GetInt32() == stockBefore - 2;
        }, ct);

        shopifyInSync.ShouldBeTrue("Shopify stock should match the ERP");
    }

    private static async Task<int> ErpAvailableAsync(HttpClient erp, string sku, CancellationToken ct)
    {
        var item = await erp.GetFromJsonAsync<JsonElement>($"/api/stock?sku={sku}", ct);
        return item.GetProperty("available").GetInt32();
    }

    private static async Task<bool> EventuallyAsync(Func<Task<bool>> condition, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + FlowTimeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await condition())
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
        }

        return false;
    }
}
