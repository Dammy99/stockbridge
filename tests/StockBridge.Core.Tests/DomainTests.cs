using StockBridge.Core.Domain;

namespace StockBridge.Core.Tests;

[Trait("Category", "Unit")]
public sealed class DomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Erp_snapshot_with_older_sequence_is_ignored()
    {
        var state = StockState.Create("SKU-1");

        state.ApplyErpSnapshot(10, 5, Now).ShouldBeTrue();
        state.ApplyErpSnapshot(7, 4, Now.AddSeconds(1)).ShouldBeFalse();
        state.ApplyErpSnapshot(7, 5, Now.AddSeconds(1)).ShouldBeFalse();

        state.ErpAvailable.ShouldBe(10);
        state.ErpSequence.ShouldBe(5);
    }

    [Fact]
    public void Shopify_observation_older_than_the_known_one_is_ignored()
    {
        var state = StockState.Create("SKU-1");

        state.ApplyShopifyObservation(8, Now).ShouldBeTrue();
        state.ApplyShopifyObservation(9, Now.AddSeconds(-5)).ShouldBeFalse();

        state.ShopifyAvailable.ShouldBe(8);
    }

    [Fact]
    public void Reservation_counts_until_the_erp_snapshot_includes_it()
    {
        var reservation = Reservation.Hold(1, "SKU-1", 2, Now);
        reservation.IsReflectedIn(100).ShouldBeFalse();

        reservation.ConfirmApplied(42);

        reservation.IsReflectedIn(41).ShouldBeFalse();
        reservation.IsReflectedIn(42).ShouldBeTrue();
    }

    [Fact]
    public void Confirming_twice_keeps_the_first_sequence()
    {
        var reservation = Reservation.Hold(1, "SKU-1", 2, Now);

        reservation.ConfirmApplied(42);
        reservation.ConfirmApplied(50);

        reservation.ErpAppliedSequence.ShouldBe(42);
    }

    [Theory]
    [InlineData(null, false, false, ProductMapping.MissingSkuIssue)]
    [InlineData("  ", false, false, ProductMapping.MissingSkuIssue)]
    [InlineData("SKU-1", true, false, ProductMapping.DuplicateSkuIssue)]
    [InlineData("SKU-1", false, true, null)]
    public void Mapping_is_syncable_only_with_a_unique_sku(string? sku, bool duplicate, bool syncable, string? issue)
    {
        var mapping = ProductMapping.Create(10, Now);
        mapping.Apply(1, 100, sku, "Product", "Variant", Now, Now);

        mapping.SetSyncability(duplicate);

        mapping.IsSyncable.ShouldBe(syncable);
        mapping.Issue.ShouldBe(issue);
    }

    [Fact]
    public void Order_without_lines_is_skipped()
    {
        var order = OrderSync.Receive(1, "#1001", 0, "USD", Now, Now, [], Now);

        order.Status.ShouldBe(OrderSyncStatus.Skipped);
    }

    [Fact]
    public void Cancelling_a_skipped_order_completes_at_once()
    {
        var order = OrderSync.Receive(1, "#1001", 0, "USD", Now, Now, [], Now);

        order.RequestCancellation(Now, Now, Now);

        order.Status.ShouldBe(OrderSyncStatus.Cancelled);
    }

    [Fact]
    public void Sending_to_erp_does_not_undo_a_requested_cancellation()
    {
        var order = OrderSync.Receive(1, "#1001", 10, "USD", Now, Now, [new OrderLine("SKU-1", "Item", 1, 10)], Now);
        order.RequestCancellation(Now, Now, Now);

        order.MarkSentToErp("SO-1", Now);

        order.Status.ShouldBe(OrderSyncStatus.CancelRequested);
        order.ErpOrderId.ShouldBe("SO-1");
    }

    [Fact]
    public void Manual_requeue_resets_attempts_and_makes_message_due()
    {
        var message = InboxMessage.Receive(MessageSource.Shopify, "orders/create", "d-1", "order:1", "{}", Now);
        message.DeadLetter(Now, "boom");

        message.RequeueManually(Now.AddMinutes(1));

        message.Status.ShouldBe(MessageStatus.Pending);
        message.Attempts.ShouldBe(0);
        message.NextAttemptAt.ShouldBe(Now.AddMinutes(1));
        message.ProcessedAt.ShouldBeNull();
    }

    [Fact]
    public void Long_errors_are_truncated()
    {
        var message = InboxMessage.Receive(MessageSource.Shopify, "orders/create", "d-1", "order:1", "{}", Now);

        message.ScheduleRetry(Now, TimeSpan.FromSeconds(1), new string('x', 5000));

        message.LastError!.Length.ShouldBe(2000);
    }
}
