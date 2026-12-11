using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using StockBridge.Core;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Integration;

namespace StockBridge.Infrastructure.Shopify;

public static class ShopifyHttpClients
{
    public const string Admin = "shopify-admin";
    public const string Auth = "shopify-auth";
    public const string Files = "shopify-files";
}

public sealed class ShopifyAdminClient(
    IHttpClientFactory httpClientFactory,
    ShopifyTokenProvider tokens,
    GraphQlCostBudget budget,
    IOptions<ShopifyOptions> options,
    TimeProvider clock) : IShopifyClient
{
    private const int DefaultCost = 10;
    private readonly ShopifyOptions _options = options.Value;

    private string LocationGid => ShopifyGid.Build("Location", _options.LocationId);

    public async Task<int?> GetAvailableAsync(long inventoryItemId, CancellationToken cancellationToken)
    {
        var data = await SendAsync(
            "GetAvailable",
            ShopifyQueries.GetAvailable,
            new { id = ShopifyGid.Build("InventoryItem", inventoryItemId), locationId = LocationGid },
            cancellationToken);

        return ReadAvailable(data["inventoryItem"]?["inventoryLevel"]);
    }

    public async Task<SetStockResult> SetAvailableAsync(
        long inventoryItemId,
        int quantity,
        int expectedCurrent,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        var variables = new
        {
            input = new
            {
                name = "available",
                reason = "correction",
                referenceDocumentUri = $"stockbridge://stock-sync/{Uri.EscapeDataString(idempotencyKey)}",
                quantities = new[]
                {
                    new
                    {
                        inventoryItemId = ShopifyGid.Build("InventoryItem", inventoryItemId),
                        locationId = LocationGid,
                        quantity,
                        changeFromQuantity = expectedCurrent
                    }
                }
            },
            idempotencyKey
        };

        var data = await SendAsync("SetAvailable", ShopifyQueries.SetAvailable, variables, cancellationToken);
        var errors = data["inventorySetQuantities"]?["userErrors"]?.AsArray() ?? [];
        if (errors.Count == 0)
        {
            return SetStockResult.Success;
        }

        var codes = errors.Select(e => e?["code"]?.GetValue<string>()).ToList();
        if (codes.Contains("CHANGE_FROM_QUANTITY_STALE") || codes.Contains("COMPARE_QUANTITY_STALE"))
        {
            return SetStockResult.Stale(null);
        }

        var message = string.Join("; ", errors.Select(e => $"{e?["code"]}: {e?["message"]}"));
        var transient = codes.Contains("IDEMPOTENCY_CONCURRENT_REQUEST");
        throw new IntegrationException($"inventorySetQuantities failed: {message}", transient);
    }

    public async Task<string> StartVariantExportAsync(CancellationToken cancellationToken)
    {
        var data = await SendAsync(
            "StartVariantExport",
            ShopifyQueries.StartBulkQuery,
            new { query = ShopifyQueries.VariantExport(_options.LocationId) },
            cancellationToken);

        var payload = data["bulkOperationRunQuery"];
        var errors = payload?["userErrors"]?.AsArray() ?? [];
        if (errors.Count > 0)
        {
            var codes = errors.Select(e => e?["code"]?.GetValue<string>()).ToList();
            var message = string.Join("; ", errors.Select(e => e?["message"]?.GetValue<string>()));
            throw new IntegrationException(
                $"bulkOperationRunQuery failed: {message}",
                isTransient: codes.Contains("OPERATION_IN_PROGRESS") || codes.Contains("LIMIT_REACHED"));
        }

        return payload?["bulkOperation"]?["id"]?.GetValue<string>()
            ?? throw new IntegrationException("bulkOperationRunQuery returned no operation.", isTransient: true);
    }

    public async Task<BulkOperationInfo> GetBulkOperationAsync(string bulkOperationId, CancellationToken cancellationToken)
    {
        var data = await SendAsync("GetBulkOperation", ShopifyQueries.GetBulkOperation, new { id = bulkOperationId }, cancellationToken, cost: 1);
        var node = data["node"] ?? throw new IntegrationException($"Bulk operation {bulkOperationId} not found.", isTransient: false);
        var url = node["url"]?.GetValue<string>();

        return new BulkOperationInfo(
            node["id"]?.GetValue<string>() ?? bulkOperationId,
            node["status"]?.GetValue<string>() ?? "UNKNOWN",
            ReadLong(node["objectCount"]),
            url is null ? null : new Uri(url),
            node["errorCode"]?.GetValue<string>());
    }

    public async IAsyncEnumerable<ShopifyVariantSnapshot> ReadVariantExportAsync(
        Uri url,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(ShopifyHttpClients.Files);
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await EnsureSuccessAsync(response, "bulk result download");

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream);
        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var node = JsonNode.Parse(line);
            if (node?["id"]?.GetValue<string>() is not { } variantGid || !variantGid.Contains("/ProductVariant/", StringComparison.Ordinal))
            {
                continue;
            }

            var inventoryItem = node["inventoryItem"];
            yield return new ShopifyVariantSnapshot(
                ShopifyGid.Parse(variantGid),
                ShopifyGid.Parse(node["product"]?["id"]?.GetValue<string>()),
                node["product"]?["title"]?.GetValue<string>() ?? string.Empty,
                node["title"]?.GetValue<string>(),
                node["sku"]?.GetValue<string>(),
                ShopifyGid.Parse(inventoryItem?["id"]?.GetValue<string>()),
                ReadAvailable(inventoryItem?["inventoryLevel"]),
                ReadDate(node["updatedAt"]));
        }
    }

    public async IAsyncEnumerable<ShopifyOrderPayload> GetOrdersUpdatedSinceAsync(
        DateTimeOffset since,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var filter = string.Create(CultureInfo.InvariantCulture, $"updated_at:>'{since.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}'");
        string? cursor = null;

        do
        {
            var data = await SendAsync(
                "OrdersUpdatedSince",
                ShopifyQueries.OrdersUpdatedSince,
                new { query = filter, after = cursor },
                cancellationToken,
                cost: 200);

            var orders = data["orders"];
            foreach (var node in orders?["nodes"]?.AsArray() ?? [])
            {
                if (node is not null)
                {
                    yield return MapOrder(node);
                }
            }

            var pageInfo = orders?["pageInfo"];
            cursor = pageInfo?["hasNextPage"]?.GetValue<bool>() == true ? pageInfo["endCursor"]?.GetValue<string>() : null;
        }
        while (cursor is not null);
    }

    public async Task<IReadOnlyList<string>> EnsureWebhooksAsync(
        Uri callbackUrl,
        IReadOnlyCollection<string> topics,
        CancellationToken cancellationToken)
    {
        var existing = await SendAsync("ListWebhooks", ShopifyQueries.ListWebhooks, new { }, cancellationToken);
        var registered = (existing["webhookSubscriptions"]?["nodes"]?.AsArray() ?? [])
            .Where(n => string.Equals(n?["uri"]?.GetValue<string>(), callbackUrl.ToString(), StringComparison.OrdinalIgnoreCase))
            .Select(n => n?["topic"]?.GetValue<string>())
            .ToHashSet(StringComparer.Ordinal);

        var created = new List<string>();
        foreach (var topic in topics.Select(ShopifyGid.TopicEnum).Where(t => !registered.Contains(t)))
        {
            var data = await SendAsync("CreateWebhook", ShopifyQueries.CreateWebhook, new { topic, uri = callbackUrl.ToString() }, cancellationToken);
            var errors = data["webhookSubscriptionCreate"]?["userErrors"]?.AsArray() ?? [];
            if (errors.Count > 0)
            {
                throw new IntegrationException(
                    $"webhookSubscriptionCreate for {topic} failed: {string.Join("; ", errors.Select(e => e?["message"]))}",
                    isTransient: false);
            }

            created.Add(topic);
        }

        return created;
    }

    private async Task<JsonNode> SendAsync(
        string operationName,
        string query,
        object variables,
        CancellationToken cancellationToken,
        int cost = DefaultCost)
    {
        var delay = budget.GetDelay(cost, clock.GetUtcNow());
        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, clock, cancellationToken);
        }

        var response = await PostAsync(operationName, query, variables, cancellationToken);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            response.Dispose();
            tokens.Invalidate();
            response = await PostAsync(operationName, query, variables, cancellationToken);
        }

        using (response)
        {
            await EnsureSuccessAsync(response, operationName);
            var body = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken)
                ?? throw new IntegrationException($"{operationName}: empty response.", isTransient: true);

            ObserveCost(body);
            ThrowOnGraphQlErrors(operationName, body);

            return body["data"] ?? throw new IntegrationException($"{operationName}: response has no data.", isTransient: true);
        }
    }

    private async Task<HttpResponseMessage> PostAsync(string operationName, string query, object variables, CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(ShopifyHttpClients.Admin);
        var uri = new Uri(_options.BaseUri, $"/admin/api/{_options.ApiVersion}/graphql.json");
        using var request = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Content = JsonContent.Create(new { query, operationName, variables }, options: JsonDefaults.Web)
        };

        request.Headers.Add("X-Shopify-Access-Token", await tokens.GetTokenAsync(cancellationToken));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        try
        {
            return await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new IntegrationException($"{operationName}: {ex.Message}", isTransient: true, innerException: ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IntegrationException($"{operationName}: request timed out.", isTransient: true, innerException: ex);
        }
    }

    private void ObserveCost(JsonNode body)
    {
        var throttle = body["extensions"]?["cost"]?["throttleStatus"];
        if (throttle is null)
        {
            return;
        }

        budget.Observe(
            new ThrottleStatus(
                throttle["maximumAvailable"]?.GetValue<double>() ?? 0,
                throttle["currentlyAvailable"]?.GetValue<double>() ?? 0,
                throttle["restoreRate"]?.GetValue<double>() ?? 0),
            clock.GetUtcNow());
    }

    private void ThrowOnGraphQlErrors(string operationName, JsonNode body)
    {
        var errors = body["errors"]?.AsArray();
        if (errors is null || errors.Count == 0)
        {
            return;
        }

        var throttled = errors.Any(e => e?["extensions"]?["code"]?.GetValue<string>() == "THROTTLED");
        var message = string.Join("; ", errors.Select(e => e?["message"]?.GetValue<string>()));
        if (throttled)
        {
            var retryAfter = budget.GetDelay(DefaultCost * 10, clock.GetUtcNow());
            throw new IntegrationException($"{operationName} throttled: {message}", isTransient: true, 429, retryAfter > TimeSpan.Zero ? retryAfter : TimeSpan.FromSeconds(2));
        }

        throw new IntegrationException($"{operationName} failed: {message}", isTransient: false);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, string operation)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var status = (int)response.StatusCode;
        var retryAfter = response.Headers.RetryAfter?.Delta;
        var detail = await response.Content.ReadAsStringAsync();
        throw new IntegrationException(
            $"{operation}: Shopify returned {status}. {Truncate(detail)}",
            IntegrationException.IsTransientStatus(status),
            status,
            retryAfter);
    }

    private static ShopifyOrderPayload MapOrder(JsonNode node)
    {
        var lines = (node["lineItems"]?["nodes"]?.AsArray() ?? [])
            .Where(l => l is not null)
            .Select(l => new ShopifyLineItemPayload(
                null,
                l!["sku"]?.GetValue<string>(),
                l["title"]?.GetValue<string>(),
                l["quantity"]?.GetValue<int>() ?? 0,
                l["originalUnitPriceSet"]?["shopMoney"]?["amount"]?.ToString(),
                ReadLong(l["variant"]?["legacyResourceId"]) is var variantId and > 0 ? variantId : null))
            .ToList();

        return new ShopifyOrderPayload(
            ReadLong(node["legacyResourceId"]),
            node["name"]?.GetValue<string>(),
            ReadDate(node["createdAt"]) ?? DateTimeOffset.MinValue,
            ReadDate(node["updatedAt"]) ?? DateTimeOffset.MinValue,
            ReadDate(node["cancelledAt"]),
            node["currencyCode"]?.GetValue<string>(),
            node["totalPriceSet"]?["shopMoney"]?["amount"]?.ToString(),
            lines);
    }

    private static int? ReadAvailable(JsonNode? inventoryLevel) =>
        (inventoryLevel?["quantities"]?.AsArray() ?? [])
            .Where(q => q?["name"]?.GetValue<string>() == "available")
            .Select(q => q?["quantity"]?.GetValue<int>())
            .FirstOrDefault();

    private static long ReadLong(JsonNode? node) =>
        node?.GetValueKind() switch
        {
            JsonValueKind.Number => node.GetValue<long>(),
            JsonValueKind.String => long.Parse(node.GetValue<string>(), CultureInfo.InvariantCulture),
            _ => 0
        };

    private static DateTimeOffset? ReadDate(JsonNode? node) =>
        node?.GetValue<string>() is { } value
            ? DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)
            : null;

    private static string Truncate(string value) => value.Length <= 300 ? value : value[..300];
}
