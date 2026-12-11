using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace StockBridge.Simulator.Shop;

public sealed partial class AdminGraphQl(
    ShopState state,
    ShopOperations operations,
    IOptions<SimulatorOptions> options,
    TimeProvider clock)
{
    private const int PageSize = 50;

    private static readonly Dictionary<string, double> Costs = new(StringComparer.Ordinal)
    {
        ["GetAvailable"] = 2,
        ["SetAvailable"] = 10,
        ["StartVariantExport"] = 10,
        ["GetBulkOperation"] = 1,
        ["OrdersUpdatedSince"] = 50,
        ["ListWebhooks"] = 5,
        ["CreateWebhook"] = 10
    };

    public JsonObject Execute(string? operationName, JsonObject variables, Uri publicBase)
    {
        var name = operationName ?? string.Empty;
        if (!Costs.TryGetValue(name, out var cost))
        {
            return Error($"Unknown operation '{name}'. The simulator supports: {string.Join(", ", Costs.Keys)}.", "UNSUPPORTED", 0, state.Spend(0).Available);
        }

        var (allowed, available) = state.Spend(cost);
        if (!allowed)
        {
            return Error("Throttled", "THROTTLED", cost, available);
        }

        var data = name switch
        {
            "GetAvailable" => GetAvailable(variables),
            "SetAvailable" => SetAvailable(variables),
            "StartVariantExport" => StartVariantExport(),
            "GetBulkOperation" => GetBulkOperation(variables, publicBase),
            "OrdersUpdatedSince" => OrdersUpdatedSince(variables),
            "ListWebhooks" => ListWebhooks(),
            _ => CreateWebhook(variables)
        };

        return new JsonObject
        {
            ["data"] = data,
            ["extensions"] = Extensions(cost, available)
        };
    }

    public string? BulkContent(string id) => state.FindBulkOperation(id)?.Content;

    private JsonObject GetAvailable(JsonObject variables)
    {
        var variant = state.FindByInventoryItem(ParseGid(variables["id"]));
        return new JsonObject
        {
            ["inventoryItem"] = variant is null ? null : new JsonObject { ["inventoryLevel"] = Level(variant.Available) }
        };
    }

    private JsonObject SetAvailable(JsonObject variables)
    {
        var input = variables["input"]?.AsObject();
        var quantity = input?["quantities"]?.AsArray().FirstOrDefault()?.AsObject();
        var key = variables["idempotencyKey"]?.GetValue<string>();
        var errors = new JsonArray();

        if (quantity is null || string.IsNullOrWhiteSpace(key))
        {
            errors.Add(UserError("INVALID_INVENTORY_ITEM", "A quantity and an idempotency key are required."));
            return SetResult(errors);
        }

        if (ParseGid(quantity["locationId"]) != options.Value.LocationId)
        {
            errors.Add(UserError("INVALID_LOCATION", "The specified location could not be found."));
            return SetResult(errors);
        }

        var target = quantity["quantity"]!.GetValue<int>();
        if (target < 0)
        {
            errors.Add(UserError("INVALID_QUANTITY_NEGATIVE", "The quantity can't be negative."));
            return SetResult(errors);
        }

        int? changeFrom = quantity["changeFromQuantity"] is JsonValue value && value.TryGetValue<int>(out var from) ? from : null;
        var outcome = state.SetAvailable(ParseGid(quantity["inventoryItemId"]), target, changeFrom, key, out var mismatch);

        if (mismatch)
        {
            errors.Add(UserError("IDEMPOTENCY_KEY_PARAMETER_MISMATCH", "The same idempotency key cannot be used with different operation parameters."));
        }
        else if (outcome.Variant is null)
        {
            errors.Add(UserError("INVALID_INVENTORY_ITEM", "The specified inventory item could not be found."));
        }
        else if (!outcome.Applied)
        {
            errors.Add(UserError("CHANGE_FROM_QUANTITY_STALE", "The changeFromQuantity value does not match persisted value."));
        }
        else if (changeFrom != target)
        {
            operations.EmitInventory([new StockChange(outcome.Variant, changeFrom ?? -1, target)]);
        }

        return SetResult(errors);
    }

    private JsonObject StartVariantExport()
    {
        var operation = state.StartBulkOperation(RenderVariants);
        return new JsonObject
        {
            ["bulkOperationRunQuery"] = new JsonObject
            {
                ["bulkOperation"] = new JsonObject { ["id"] = operation.Id, ["status"] = "CREATED" },
                ["userErrors"] = new JsonArray()
            }
        };
    }

    private JsonObject GetBulkOperation(JsonObject variables, Uri publicBase)
    {
        var id = variables["id"]?.GetValue<string>() ?? string.Empty;
        var operation = state.FindBulkOperation(id);
        if (operation is null)
        {
            return new JsonObject { ["node"] = null };
        }

        var completed = clock.GetUtcNow() >= operation.CompletesAt;
        var number = id[(id.LastIndexOf('/') + 1)..];
        return new JsonObject
        {
            ["node"] = new JsonObject
            {
                ["id"] = operation.Id,
                ["status"] = completed ? "COMPLETED" : "RUNNING",
                ["errorCode"] = null,
                ["objectCount"] = (completed ? operation.ObjectCount : operation.ObjectCount / 2).ToString(CultureInfo.InvariantCulture),
                ["url"] = completed ? new Uri(publicBase, $"/bulk/{number}.jsonl").ToString() : null
            }
        };
    }

    private JsonObject OrdersUpdatedSince(JsonObject variables)
    {
        var query = variables["query"]?.GetValue<string>() ?? string.Empty;
        var since = UpdatedAfter().Match(query) is { Success: true } match
            ? DateTimeOffset.Parse(match.Groups["at"].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)
            : DateTimeOffset.MinValue;

        var offset = int.TryParse(variables["after"]?.GetValue<string>(), CultureInfo.InvariantCulture, out var after) ? after : 0;
        var matching = state.Orders.Where(o => o.UpdatedAt > since).OrderBy(o => o.UpdatedAt).ToList();
        var page = matching.Skip(offset).Take(PageSize).ToList();
        var next = offset + page.Count;

        var nodes = new JsonArray();
        foreach (var order in page)
        {
            nodes.Add(OrderNode(order));
        }

        return new JsonObject
        {
            ["orders"] = new JsonObject
            {
                ["pageInfo"] = new JsonObject
                {
                    ["hasNextPage"] = next < matching.Count,
                    ["endCursor"] = next.ToString(CultureInfo.InvariantCulture)
                },
                ["nodes"] = nodes
            }
        };
    }

    private JsonObject ListWebhooks()
    {
        var nodes = new JsonArray();
        foreach (var subscription in state.Subscriptions)
        {
            nodes.Add(new JsonObject { ["id"] = subscription.Id, ["topic"] = subscription.Topic, ["uri"] = subscription.Uri });
        }

        return new JsonObject { ["webhookSubscriptions"] = new JsonObject { ["nodes"] = nodes } };
    }

    private JsonObject CreateWebhook(JsonObject variables)
    {
        var subscription = state.Subscribe(
            variables["topic"]?.GetValue<string>() ?? string.Empty,
            variables["uri"]?.GetValue<string>() ?? string.Empty);

        return new JsonObject
        {
            ["webhookSubscriptionCreate"] = new JsonObject
            {
                ["webhookSubscription"] = new JsonObject { ["id"] = subscription.Id, ["topic"] = subscription.Topic, ["uri"] = subscription.Uri },
                ["userErrors"] = new JsonArray()
            }
        };
    }

    private (string Content, int Count) RenderVariants(IReadOnlyList<ShopProduct> products)
    {
        var builder = new StringBuilder();
        var count = 0;
        foreach (var product in products)
        {
            foreach (var variant in product.Variants)
            {
                var line = new JsonObject
                {
                    ["id"] = $"gid://shopify/ProductVariant/{variant.Id}",
                    ["sku"] = variant.Sku,
                    ["title"] = variant.Title,
                    ["updatedAt"] = variant.UpdatedAt.ToString("O", CultureInfo.InvariantCulture),
                    ["product"] = new JsonObject { ["id"] = $"gid://shopify/Product/{product.Id}", ["title"] = product.Title },
                    ["inventoryItem"] = new JsonObject
                    {
                        ["id"] = $"gid://shopify/InventoryItem/{variant.InventoryItemId}",
                        ["inventoryLevel"] = Level(variant.Available)
                    }
                };

                builder.Append(line.ToJsonString()).Append('\n');
                count++;
            }
        }

        return (builder.ToString(), count);
    }

    private static JsonObject OrderNode(ShopOrder order)
    {
        var lines = new JsonArray();
        foreach (var line in order.Lines)
        {
            lines.Add(new JsonObject
            {
                ["sku"] = line.Sku,
                ["title"] = line.Title,
                ["quantity"] = line.Quantity,
                ["originalUnitPriceSet"] = Money(line.Price),
                ["variant"] = new JsonObject { ["legacyResourceId"] = line.VariantId.ToString(CultureInfo.InvariantCulture) }
            });
        }

        return new JsonObject
        {
            ["legacyResourceId"] = order.Id.ToString(CultureInfo.InvariantCulture),
            ["name"] = order.Name,
            ["createdAt"] = order.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            ["updatedAt"] = order.UpdatedAt.ToString("O", CultureInfo.InvariantCulture),
            ["cancelledAt"] = order.CancelledAt?.ToString("O", CultureInfo.InvariantCulture),
            ["currencyCode"] = order.Currency,
            ["totalPriceSet"] = Money(order.Total),
            ["lineItems"] = new JsonObject { ["nodes"] = lines }
        };
    }

    private static JsonObject Money(decimal amount) =>
        new() { ["shopMoney"] = new JsonObject { ["amount"] = WebhookPayloads.Money(amount) } };

    private static JsonObject Level(int available) => new()
    {
        ["quantities"] = new JsonArray(new JsonObject { ["name"] = "available", ["quantity"] = available })
    };

    private static JsonObject SetResult(JsonArray errors) => new()
    {
        ["inventorySetQuantities"] = new JsonObject
        {
            ["inventoryAdjustmentGroup"] = errors.Count == 0 ? new JsonObject { ["reason"] = "Inventory correction" } : null,
            ["userErrors"] = errors
        }
    };

    private static JsonObject UserError(string code, string message) => new()
    {
        ["code"] = code,
        ["field"] = new JsonArray("input"),
        ["message"] = message
    };

    private JsonObject Error(string message, string code, double cost, double available) => new()
    {
        ["errors"] = new JsonArray(new JsonObject
        {
            ["message"] = message,
            ["extensions"] = new JsonObject { ["code"] = code }
        }),
        ["extensions"] = Extensions(cost, available)
    };

    private JsonObject Extensions(double cost, double available) => new()
    {
        ["cost"] = new JsonObject
        {
            ["requestedQueryCost"] = cost,
            ["actualQueryCost"] = cost,
            ["throttleStatus"] = new JsonObject
            {
                ["maximumAvailable"] = options.Value.ThrottleMaximum,
                ["currentlyAvailable"] = Math.Round(available, 1),
                ["restoreRate"] = options.Value.ThrottleRestoreRate
            }
        }
    };

    private static long ParseGid(JsonNode? node)
    {
        var value = node?.GetValue<string>() ?? string.Empty;
        var tail = value[(value.LastIndexOf('/') + 1)..];
        return long.TryParse(tail, CultureInfo.InvariantCulture, out var id) ? id : 0;
    }

    [GeneratedRegex(@"updated_at:>'(?<at>[^']+)'")]
    private static partial Regex UpdatedAfter();
}
