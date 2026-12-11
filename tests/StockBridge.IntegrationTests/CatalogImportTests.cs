using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Domain;
using StockBridge.IntegrationTests.Infrastructure;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace StockBridge.IntegrationTests;

[Collection(SyncCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CatalogImportTests(SyncEnvironment environment) : SyncTestBase(environment), IDisposable
{
    private const int VariantCount = 10_000;
    private const string GraphQlPath = "/admin/api/2026-10/graphql.json";

    private readonly WireMockServer _shopify = WireMockServer.Start();

    [Fact]
    public async Task AC6_bulk_import_of_ten_thousand_variants_completes_without_throttling_errors()
    {
        StubShopify();
        await using var worker = Env.CreateWorker(new Uri(_shopify.Url!));

        var run = await worker.RunJobAsync(JobKind.Import, Ct);

        run.Status.ShouldBe(JobStatus.Succeeded, run.LastError);
        run.ObjectCount.ShouldBe(VariantCount);
        run.BulkOperationId.ShouldBe("gid://shopify/BulkOperation/42");

        var imported = await QueryAsync(db => db.ProductMappings.CountAsync(m => m.ShopifyVariantId >= 900_000_000 && m.ShopifyVariantId < 1_000_000_000, Ct));
        imported.ShouldBe(VariantCount);

        var flagged = await QueryAsync(db => db.ProductMappings.CountAsync(m => m.ShopifyVariantId >= 900_000_000 && m.ShopifyVariantId < 1_000_000_000 && !m.IsSyncable, Ct));
        flagged.ShouldBe(0);

        var observed = await QueryAsync(db => db.StockStates.AsNoTracking().SingleAsync(s => s.Sku == "BULK-09999", Ct));
        observed.ShopifyAvailable.ShouldBe(9999 % 50);

        _shopify.LogEntries.Count(e => e.RequestMessage?.Path == GraphQlPath).ShouldBeGreaterThanOrEqualTo(3);
    }

    public void Dispose() => _shopify.Dispose();

    private void StubShopify()
    {
        _shopify
            .Given(Request.Create().WithPath("/admin/oauth/access_token").UsingPost())
            .RespondWith(Response.Create().WithBodyAsJson(new { access_token = "shpat_test", scope = "read_products", expires_in = 86_399 }));

        _shopify
            .Given(Request.Create().WithPath(GraphQlPath).UsingPost().WithBody(new JsonPartialMatcher(new { operationName = "StartVariantExport" })))
            .RespondWith(Response.Create().WithBody(JsonSerializer.Serialize(new
            {
                data = new
                {
                    bulkOperationRunQuery = new
                    {
                        bulkOperation = new { id = "gid://shopify/BulkOperation/42", status = "CREATED" },
                        userErrors = Array.Empty<object>()
                    }
                },
                extensions = Cost(10, 5)
            })));

        _shopify
            .Given(Request.Create().WithPath(GraphQlPath).UsingPost().WithBody(new JsonPartialMatcher(new { operationName = "GetBulkOperation" })))
            .InScenario("bulk")
            .WillSetStateTo("completed")
            .RespondWith(Response.Create().WithBody(BulkStatus("RUNNING", null)));

        _shopify
            .Given(Request.Create().WithPath(GraphQlPath).UsingPost().WithBody(new JsonPartialMatcher(new { operationName = "GetBulkOperation" })))
            .InScenario("bulk")
            .WhenStateIs("completed")
            .RespondWith(Response.Create().WithBody(BulkStatus("COMPLETED", $"{_shopify.Url}/bulk/42.jsonl")));

        _shopify
            .Given(Request.Create().WithPath("/bulk/42.jsonl").UsingGet())
            .RespondWith(Response.Create().WithHeader("Content-Type", "application/jsonl").WithBody(BuildExport()));
    }

    private static string BulkStatus(string status, string? url) =>
        JsonSerializer.Serialize(new
        {
            data = new
            {
                node = new
                {
                    id = "gid://shopify/BulkOperation/42",
                    status,
                    errorCode = (string?)null,
                    objectCount = (status == "COMPLETED" ? VariantCount : VariantCount / 2).ToString(CultureInfo.InvariantCulture),
                    url
                }
            },
            extensions = Cost(1, 3)
        });

    private static object Cost(int cost, int available) => new
    {
        cost = new
        {
            requestedQueryCost = cost,
            actualQueryCost = cost,
            throttleStatus = new { maximumAvailable = 1000, currentlyAvailable = available, restoreRate = 50 }
        }
    };

    private static string BuildExport()
    {
        var builder = new StringBuilder(VariantCount * 330);
        for (var i = 0; i < VariantCount; i++)
        {
            builder.Append(JsonSerializer.Serialize(new
            {
                id = $"gid://shopify/ProductVariant/{900_000_000 + i}",
                sku = $"BULK-{i:D5}",
                title = $"Size {i % 5}",
                updatedAt = "2026-12-01T10:00:00Z",
                product = new { id = $"gid://shopify/Product/{800_000_000 + (i / 5)}", title = $"Bulk product {i / 5}" },
                inventoryItem = new
                {
                    id = $"gid://shopify/InventoryItem/{700_000_000 + i}",
                    inventoryLevel = new { quantities = new[] { new { name = "available", quantity = i % 50 } } }
                }
            })).Append('\n');
        }

        return builder.ToString();
    }
}
