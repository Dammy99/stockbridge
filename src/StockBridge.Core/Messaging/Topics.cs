namespace StockBridge.Core.Messaging;

public static class Topics
{
    public const string OrderCreated = "orders/create";
    public const string OrderCancelled = "orders/cancelled";
    public const string ProductUpdated = "products/update";
    public const string InventoryLevelUpdated = "inventory_levels/update";
    public const string ErpStockChanged = "erp/stock-changed";
    public const string StockDriftCheck = "internal/stock-drift-check";

    public static IReadOnlyCollection<string> ShopifyWebhookTopics { get; } =
        [OrderCreated, OrderCancelled, ProductUpdated, InventoryLevelUpdated];
}

public static class OutboxTypes
{
    public const string CreateErpOrder = "erp.create-order";
    public const string CancelErpOrder = "erp.cancel-order";
    public const string PushStock = "shopify.push-stock";
}

public static class AggregateKeys
{
    public static string Order(long shopifyOrderId) => $"order:{shopifyOrderId}";

    public static string Sku(string sku) => $"sku:{sku}";

    public static string Product(long productId) => $"product:{productId}";

    public static string InventoryItem(long inventoryItemId) => $"item:{inventoryItemId}";
}
