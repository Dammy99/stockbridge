using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;

namespace StockBridge.Core.Catalog;

public sealed record VariantData(
    long VariantId,
    long ProductId,
    long InventoryItemId,
    string? Sku,
    string ProductTitle,
    string? VariantTitle,
    DateTimeOffset? UpdatedAt);

public sealed class MappingService(IStockBridgeDb db, TimeProvider clock)
{
    public async Task<IReadOnlyList<ProductMapping>> UpsertAsync(IReadOnlyCollection<VariantData> variants, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var ids = variants.Select(v => v.VariantId).ToList();
        var existing = await db.ProductMappings
            .Where(m => ids.Contains(m.ShopifyVariantId))
            .ToDictionaryAsync(m => m.ShopifyVariantId, cancellationToken);

        var affectedSkus = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<ProductMapping>(variants.Count);

        foreach (var variant in variants)
        {
            if (!existing.TryGetValue(variant.VariantId, out var mapping))
            {
                mapping = ProductMapping.Create(variant.VariantId, now);
                db.ProductMappings.Add(mapping);
                existing[variant.VariantId] = mapping;
            }

            if (mapping.Sku is { } previousSku)
            {
                affectedSkus.Add(previousSku);
            }

            mapping.Apply(
                variant.ProductId,
                variant.InventoryItemId,
                variant.Sku,
                variant.ProductTitle,
                variant.VariantTitle,
                variant.UpdatedAt,
                now);

            if (mapping.Sku is { } sku)
            {
                affectedSkus.Add(sku);
            }

            result.Add(mapping);
        }

        await RefreshSyncabilityAsync(affectedSkus, result, cancellationToken);
        return result;
    }

    private async Task RefreshSyncabilityAsync(
        IReadOnlyCollection<string> skus,
        IReadOnlyList<ProductMapping> touched,
        CancellationToken cancellationToken)
    {
        var stored = await db.ProductMappings
            .Where(m => m.Sku != null && skus.Contains(m.Sku))
            .ToListAsync(cancellationToken);

        var all = stored
            .Concat(db.ProductMappings.Local.Where(m => m.Sku is not null && skus.Contains(m.Sku)))
            .Concat(touched)
            .Distinct()
            .ToList();

        var counts = all
            .Where(m => m.Sku is not null)
            .GroupBy(m => m.Sku!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        foreach (var mapping in all)
        {
            var isDuplicate = mapping.Sku is { } sku && counts.GetValueOrDefault(sku) > 1;
            mapping.SetSyncability(isDuplicate);
        }
    }
}
