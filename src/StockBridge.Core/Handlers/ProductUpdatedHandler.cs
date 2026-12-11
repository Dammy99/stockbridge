using StockBridge.Core.Catalog;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;

namespace StockBridge.Core.Handlers;

public sealed class ProductUpdatedHandler(MappingService mappings) : IInboxHandler
{
    public string Topic => Topics.ProductUpdated;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var payload = JsonDefaults.Deserialize<ShopifyProductPayload>(message.Payload, JsonDefaults.Shopify);

        var variants = payload.Variants
            .Select(v => new VariantData(
                v.Id,
                payload.Id,
                v.InventoryItemId,
                v.Sku,
                payload.Title,
                v.Title,
                payload.UpdatedAt))
            .ToList();

        await mappings.UpsertAsync(variants, cancellationToken);
    }
}
