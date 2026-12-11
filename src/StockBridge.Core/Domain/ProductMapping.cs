namespace StockBridge.Core.Domain;

public sealed class ProductMapping
{
    public const string MissingSkuIssue = "Missing SKU";
    public const string DuplicateSkuIssue = "Duplicate SKU";

    private ProductMapping()
    {
    }

    public long ShopifyVariantId { get; private set; }
    public long ShopifyProductId { get; private set; }
    public long InventoryItemId { get; private set; }
    public string? Sku { get; private set; }
    public string ProductTitle { get; private set; } = string.Empty;
    public string? VariantTitle { get; private set; }
    public bool IsSyncable { get; private set; }
    public string? Issue { get; private set; }
    public DateTimeOffset? ShopifyUpdatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static ProductMapping Create(long variantId, DateTimeOffset now) =>
        new() { ShopifyVariantId = variantId, UpdatedAt = now };

    public void Apply(
        long productId,
        long inventoryItemId,
        string? sku,
        string productTitle,
        string? variantTitle,
        DateTimeOffset? shopifyUpdatedAt,
        DateTimeOffset now)
    {
        ShopifyProductId = productId;
        InventoryItemId = inventoryItemId;
        Sku = string.IsNullOrWhiteSpace(sku) ? null : sku.Trim();
        ProductTitle = productTitle;
        VariantTitle = variantTitle;
        ShopifyUpdatedAt = shopifyUpdatedAt ?? ShopifyUpdatedAt;
        UpdatedAt = now;
    }

    public void SetSyncability(bool isDuplicate)
    {
        Issue = Sku is null ? MissingSkuIssue : isDuplicate ? DuplicateSkuIssue : null;
        IsSyncable = Issue is null;
    }
}
