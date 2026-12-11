using StockBridge.Core.Analytics;

namespace StockBridge.Core.Tests;

[Trait("Category", "Unit")]
public sealed class AbcAnalysisTests
{
    [Fact]
    public void Products_are_classified_by_cumulative_revenue_share()
    {
        var result = AbcAnalysis.Classify(
        [
            Product("C1", 20),
            Product("A1", 500),
            Product("B1", 100),
            Product("A2", 300),
            Product("B2", 50),
            Product("C2", 30)
        ]);

        result.Select(r => (r.Product.Sku, r.Class)).ShouldBe(
        [
            ("A1", 'A'),
            ("A2", 'A'),
            ("B1", 'B'),
            ("B2", 'B'),
            ("C2", 'C'),
            ("C1", 'C')
        ]);
        result[^1].CumulativeShare.ShouldBe(1m);
    }

    [Fact]
    public void Product_that_crosses_the_threshold_belongs_to_the_lower_class() =>
        AbcAnalysis.Classify([Product("BIG", 79), Product("NEXT", 21)])
            .Select(r => r.Class)
            .ShouldBe(['A', 'A']);

    [Fact]
    public void Products_without_revenue_are_ignored() =>
        AbcAnalysis.Classify([Product("FREE", 0)]).ShouldBeEmpty();

    private static ProductRevenue Product(string sku, decimal revenue) => new(sku, sku, 1, revenue);
}
