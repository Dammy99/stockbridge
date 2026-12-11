using StockBridge.Core.Domain;
using StockBridge.Core.Stock;

namespace StockBridge.Core.Tests;

[Trait("Category", "Unit")]
public sealed class StockTargetTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Without_reservations_target_is_erp_available() =>
        StockTarget.Calculate(10, 5, []).ShouldBe(10);

    [Fact]
    public void Unconfirmed_reservations_are_held_back()
    {
        var reservations = new[] { Hold(1, 2), Hold(2, 3) };

        StockTarget.Calculate(10, 5, reservations).ShouldBe(5);
    }

    [Fact]
    public void Reservation_already_in_the_erp_snapshot_is_not_subtracted_twice()
    {
        var reflected = Hold(1, 2);
        reflected.ConfirmApplied(5);

        StockTarget.Calculate(8, 5, [reflected]).ShouldBe(8);
    }

    [Fact]
    public void Reservation_confirmed_after_the_snapshot_still_counts()
    {
        var later = Hold(1, 2);
        later.ConfirmApplied(7);

        StockTarget.Calculate(10, 5, [later]).ShouldBe(8);
    }

    [Fact]
    public void Cancelled_reservations_are_ignored()
    {
        var cancelled = Hold(1, 4);
        cancelled.Cancel();

        StockTarget.Calculate(10, 5, [cancelled]).ShouldBe(10);
    }

    [Fact]
    public void Target_never_goes_below_zero() =>
        StockTarget.Calculate(1, 5, [Hold(1, 3)]).ShouldBe(0);

    private static Reservation Hold(long orderId, int quantity) => Reservation.Hold(orderId, "SKU-1", quantity, Now);
}
