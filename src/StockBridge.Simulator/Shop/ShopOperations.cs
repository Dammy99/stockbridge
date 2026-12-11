using Microsoft.Extensions.Options;

namespace StockBridge.Simulator.Shop;

public sealed class ShopOperations(ShopState state, WebhookSender webhooks, IOptions<SimulatorOptions> options)
{
    public const string OrderCreated = "orders/create";
    public const string OrderCancelled = "orders/cancelled";
    public const string InventoryLevelUpdated = "inventory_levels/update";
    public const string ProductUpdated = "products/update";

    private long LocationId => options.Value.LocationId;

    public ShopOrder? PlaceOrder(IReadOnlyList<(string Sku, int Quantity)>? requested, bool silent = false, bool deliverCreate = true)
    {
        var lines = requested is { Count: > 0 } ? Resolve(requested) : PickRandomLines();
        if (lines.Count == 0)
        {
            return null;
        }

        var (order, changes) = state.CreateOrder(lines);
        if (!silent)
        {
            if (deliverCreate)
            {
                webhooks.Enqueue(OrderCreated, WebhookPayloads.Order(order));
            }

            EmitInventory(changes);
        }

        return order;
    }

    public ShopOrder? CancelOrder(long orderId, bool silent = false)
    {
        var (order, changes) = state.CancelOrder(orderId);
        if (order is null || changes.Count == 0)
        {
            return order;
        }

        if (!silent)
        {
            webhooks.Enqueue(OrderCancelled, WebhookPayloads.Order(order));
            EmitInventory(changes);
        }

        return order;
    }

    public void DeliverOrderCreated(ShopOrder order) => webhooks.Enqueue(OrderCreated, WebhookPayloads.Order(order));

    public StockChange? AdjustStock(string sku, int delta)
    {
        var variant = state.FindBySku(sku);
        if (variant is null)
        {
            return null;
        }

        var change = state.AdjustStock(variant.InventoryItemId, delta);
        if (change is not null)
        {
            EmitInventory([change]);
        }

        return change;
    }

    public ShopProduct? TouchProduct(long productId)
    {
        var product = state.TouchProduct(productId);
        if (product is not null)
        {
            webhooks.Enqueue(ProductUpdated, WebhookPayloads.Product(product));
        }

        return product;
    }

    public void EmitInventory(IEnumerable<StockChange> changes)
    {
        foreach (var change in changes.Where(c => c.Before != c.After))
        {
            webhooks.Enqueue(InventoryLevelUpdated, WebhookPayloads.InventoryLevel(change.Variant, LocationId));
        }
    }

    private List<(ShopVariant Variant, int Quantity)> Resolve(IReadOnlyList<(string Sku, int Quantity)> requested) =>
        [.. requested
            .Select(r => (Variant: state.FindBySku(r.Sku), r.Quantity))
            .Where(r => r.Variant is not null && r.Quantity > 0)
            .Select(r => (r.Variant!, r.Quantity))];

    private List<(ShopVariant Variant, int Quantity)> PickRandomLines()
    {
        var candidates = state.Variants.Where(v => v.Sku is not null && v.Available > 2 && v.Price < 500).ToList();
        if (candidates.Count == 0)
        {
            return [];
        }

        var count = Random.Shared.Next(1, Math.Min(3, candidates.Count) + 1);
        return [.. candidates
            .OrderBy(_ => Random.Shared.Next())
            .Take(count)
            .Select(v => (v, Random.Shared.Next(1, 3)))];
    }
}
