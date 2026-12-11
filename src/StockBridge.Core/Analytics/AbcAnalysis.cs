namespace StockBridge.Core.Analytics;

public sealed record ProductRevenue(string Sku, string Title, int UnitsSold, decimal Revenue);

public sealed record AbcItem(ProductRevenue Product, char Class, decimal Share, decimal CumulativeShare);

public static class AbcAnalysis
{
    public const decimal ClassAThreshold = 0.80m;
    public const decimal ClassBThreshold = 0.95m;

    public static IReadOnlyList<AbcItem> Classify(IEnumerable<ProductRevenue> products)
    {
        var ordered = products
            .Where(p => p.Revenue > 0)
            .OrderByDescending(p => p.Revenue)
            .ThenBy(p => p.Sku, StringComparer.Ordinal)
            .ToList();

        var total = ordered.Sum(p => p.Revenue);
        if (total == 0)
        {
            return [];
        }

        var result = new List<AbcItem>(ordered.Count);
        var before = 0m;
        foreach (var product in ordered)
        {
            var share = product.Revenue / total;
            var cumulative = before + share;
            var @class = before < ClassAThreshold ? 'A' : before < ClassBThreshold ? 'B' : 'C';
            result.Add(new AbcItem(product, @class, share, cumulative));
            before = cumulative;
        }

        return result;
    }
}
