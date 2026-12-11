using System.Globalization;
using System.Text.Json;

namespace StockBridge.Simulator.Shop;

public static class WebhookPayloads
{
    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static object Order(ShopOrder order) => new
    {
        id = order.Id,
        admin_graphql_api_id = $"gid://shopify/Order/{order.Id}",
        name = order.Name,
        created_at = order.CreatedAt,
        updated_at = order.UpdatedAt,
        cancelled_at = order.CancelledAt,
        cancel_reason = order.CancelledAt is null ? null : "customer",
        currency = order.Currency,
        total_price = Money(order.Total),
        line_items = order.Lines.Select(l => new
        {
            id = l.Id,
            variant_id = l.VariantId,
            sku = l.Sku,
            title = l.Title,
            quantity = l.Quantity,
            price = Money(l.Price)
        })
    };

    public static object InventoryLevel(ShopVariant variant, long locationId) => new
    {
        inventory_item_id = variant.InventoryItemId,
        location_id = locationId,
        available = variant.Available,
        updated_at = variant.UpdatedAt,
        admin_graphql_api_id = $"gid://shopify/InventoryLevel/{locationId}?inventory_item_id={variant.InventoryItemId}"
    };

    public static object Product(ShopProduct product) => new
    {
        id = product.Id,
        admin_graphql_api_id = $"gid://shopify/Product/{product.Id}",
        title = product.Title,
        updated_at = product.UpdatedAt,
        variants = product.Variants.Select(v => new
        {
            id = v.Id,
            sku = v.Sku,
            title = v.Title,
            price = Money(v.Price),
            inventory_item_id = v.InventoryItemId,
            inventory_quantity = v.Available
        })
    };

    public static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
