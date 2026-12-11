using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Domain;
using StockBridge.Core.Security;
using StockBridge.IntegrationTests.Infrastructure;

namespace StockBridge.IntegrationTests;

[Collection(SyncCollection.Name)]
[Trait("Category", "Burst")]
public sealed class BurstTests(SyncEnvironment environment) : SyncTestBase(environment)
{
    private const int Orders = 500;
    private const int Duplicates = 50;
    private static readonly string[] Skus = ["ECS", "PHL4", "CWF", "RDP22-BLACK", "SSJ-M", "TRS-42", "CMB-L", "NFH-M"];

    [Fact]
    public async Task AC8_burst_of_500_orders_is_processed_exactly_once_with_fast_webhook_responses()
    {
        var deliveries = Enumerable.Range(0, Orders).Select(BuildDelivery).ToList();
        var resent = deliveries.Take(Duplicates).ToList();
        var latencies = new ConcurrentBag<double>();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var processing = Task.Run(() => Env.Worker.RunForAsync(TimeSpan.FromSeconds(55), cts.Token), cts.Token);

        await Parallel.ForEachAsync(
            deliveries.Concat(resent),
            new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = Ct },
            async (delivery, token) =>
            {
                using var request = delivery.ToRequest();
                var stopwatch = Stopwatch.StartNew();
                using var response = await Env.ApiClient.SendAsync(request, token);
                latencies.Add(stopwatch.Elapsed.TotalMilliseconds);
                response.EnsureSuccessStatusCode();
            });

        await cts.CancelAsync();
        try
        {
            await processing;
        }
        catch (OperationCanceledException)
        {
        }

        await Env.Worker.SettleAsync(Ct, TimeSpan.FromSeconds(120));

        var sorted = latencies.Order().ToList();
        var p95 = sorted[(int)Math.Ceiling(sorted.Count * 0.95) - 1];
        p95.ShouldBeLessThan(500, $"webhook p95 was {p95:0} ms");

        var erpOrders = await ErpOrdersAsync();
        erpOrders.Count.ShouldBe(Orders);
        erpOrders.Select(o => o.ExternalId).Distinct().Count().ShouldBe(Orders);

        var inbox = await QueryAsync(db => db.InboxMessages.AsNoTracking().Where(m => m.Topic == "orders/create").ToListAsync(Ct));
        inbox.Count.ShouldBe(Orders);
        inbox.Sum(m => m.DuplicateCount).ShouldBe(Duplicates);
        inbox.ShouldAllBe(m => m.Status == MessageStatus.Done);

        (await QueryAsync(db => db.OutboxMessages.CountAsync(m => m.Status == MessageStatus.DeadLettered, Ct))).ShouldBe(0);
        (await QueryAsync(db => db.Reservations.CountAsync(Ct))).ShouldBe(0);
    }

    private static Delivery BuildDelivery(int index)
    {
        var id = 9_000_000_000L + index;
        var sku = Skus[index % Skus.Length];
        var now = DateTimeOffset.UtcNow;
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            id,
            name = string.Create(CultureInfo.InvariantCulture, $"#B{index:D4}"),
            created_at = now,
            updated_at = now,
            cancelled_at = (DateTimeOffset?)null,
            currency = "USD",
            total_price = "10.00",
            line_items = new[] { new { id = id * 10, sku, title = sku, quantity = 1, price = "10.00", variant_id = 1 } }
        });

        return new Delivery(Guid.NewGuid().ToString(), payload);
    }

    private sealed record Delivery(string WebhookId, byte[] Body)
    {
        public HttpRequestMessage ToRequest()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/shopify")
            {
                Content = new ByteArrayContent(Body)
            };
            request.Content.Headers.ContentType = new("application/json");
            request.Headers.Add("X-Shopify-Topic", "orders/create");
            request.Headers.Add("X-Shopify-Webhook-Id", WebhookId);
            request.Headers.Add("X-Shopify-Hmac-Sha256", WebhookSignature.Compute(Body, SyncEnvironment.ShopifySecret));
            request.Headers.Add("X-Shopify-Triggered-At", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            return request;
        }
    }
}
