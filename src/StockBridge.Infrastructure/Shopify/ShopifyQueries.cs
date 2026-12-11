namespace StockBridge.Infrastructure.Shopify;

internal static class ShopifyQueries
{
    public const string GetAvailable = """
        query GetAvailable($id: ID!, $locationId: ID!) {
          inventoryItem(id: $id) {
            inventoryLevel(locationId: $locationId) {
              quantities(names: ["available"]) { name quantity }
            }
          }
        }
        """;

    public const string SetAvailable = """
        mutation SetAvailable($input: InventorySetQuantitiesInput!, $idempotencyKey: String!) {
          inventorySetQuantities(input: $input) @idempotent(key: $idempotencyKey) {
            inventoryAdjustmentGroup { reason changes { name delta } }
            userErrors { code field message }
          }
        }
        """;

    public const string StartBulkQuery = """
        mutation StartVariantExport($query: String!) {
          bulkOperationRunQuery(query: $query) {
            bulkOperation { id status }
            userErrors { field message code }
          }
        }
        """;

    public const string GetBulkOperation = """
        query GetBulkOperation($id: ID!) {
          node(id: $id) {
            ... on BulkOperation { id status errorCode objectCount url }
          }
        }
        """;

    public const string OrdersUpdatedSince = """
        query OrdersUpdatedSince($query: String!, $after: String) {
          orders(first: 50, after: $after, query: $query, sortKey: UPDATED_AT) {
            pageInfo { hasNextPage endCursor }
            nodes {
              legacyResourceId
              name
              createdAt
              updatedAt
              cancelledAt
              currencyCode
              totalPriceSet { shopMoney { amount } }
              lineItems(first: 100) {
                nodes {
                  sku
                  title
                  quantity
                  originalUnitPriceSet { shopMoney { amount } }
                  variant { legacyResourceId }
                }
              }
            }
          }
        }
        """;

    public const string ListWebhooks = """
        query ListWebhooks {
          webhookSubscriptions(first: 100) {
            nodes { id topic uri }
          }
        }
        """;

    public const string CreateWebhook = """
        mutation CreateWebhook($topic: WebhookSubscriptionTopic!, $uri: String!) {
          webhookSubscriptionCreate(topic: $topic, webhookSubscription: { uri: $uri, format: JSON }) {
            webhookSubscription { id topic uri }
            userErrors { field message }
          }
        }
        """;

    public static string VariantExport(long locationId) => $$"""
        {
          productVariants {
            edges {
              node {
                id
                sku
                title
                updatedAt
                product { id title }
                inventoryItem {
                  id
                  inventoryLevel(locationId: "{{ShopifyGid.Build("Location", locationId)}}") {
                    quantities(names: ["available"]) { name quantity }
                  }
                }
              }
            }
          }
        }
        """;
}
