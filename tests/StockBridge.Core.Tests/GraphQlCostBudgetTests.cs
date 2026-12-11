using StockBridge.Core.Integration;

namespace StockBridge.Core.Tests;

[Trait("Category", "Unit")]
public sealed class GraphQlCostBudgetTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Unknown_budget_never_delays() =>
        new GraphQlCostBudget().GetDelay(500, Now).ShouldBe(TimeSpan.Zero);

    [Fact]
    public void Enough_budget_spends_without_delay()
    {
        var budget = new GraphQlCostBudget();
        budget.Observe(new ThrottleStatus(1000, 100, 50), Now);

        budget.GetDelay(60, Now).ShouldBe(TimeSpan.Zero);
        budget.Estimate(Now).ShouldBe(40);
    }

    [Fact]
    public void Missing_budget_waits_for_the_restore_rate()
    {
        var budget = new GraphQlCostBudget();
        budget.Observe(new ThrottleStatus(1000, 10, 50), Now);

        budget.GetDelay(110, Now).ShouldBe(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void Budget_restores_over_time_up_to_the_maximum()
    {
        var budget = new GraphQlCostBudget();
        budget.Observe(new ThrottleStatus(1000, 0, 50), Now);

        budget.Estimate(Now.AddSeconds(4)).ShouldBe(200);
        budget.Estimate(Now.AddMinutes(10)).ShouldBe(1000);
    }

    [Fact]
    public void Request_bigger_than_the_bucket_waits_for_a_full_bucket_only()
    {
        var budget = new GraphQlCostBudget();
        budget.Observe(new ThrottleStatus(100, 0, 10), Now);

        budget.GetDelay(5000, Now).ShouldBe(TimeSpan.FromSeconds(10));
    }
}
