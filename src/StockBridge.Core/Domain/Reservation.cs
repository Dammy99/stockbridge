namespace StockBridge.Core.Domain;

public sealed class Reservation
{
    private Reservation()
    {
    }

    public long Id { get; private set; }
    public long ShopifyOrderId { get; private set; }
    public string Sku { get; private set; } = string.Empty;
    public int Quantity { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public long? ErpAppliedSequence { get; private set; }
    public bool IsCancelled { get; private set; }

    public static Reservation Hold(long shopifyOrderId, string sku, int quantity, DateTimeOffset now) =>
        new()
        {
            ShopifyOrderId = shopifyOrderId,
            Sku = sku,
            Quantity = quantity,
            CreatedAt = now
        };

    public void ConfirmApplied(long erpSequence) => ErpAppliedSequence ??= erpSequence;

    public void Cancel() => IsCancelled = true;

    public bool IsReflectedIn(long erpSnapshotSequence) =>
        ErpAppliedSequence is { } applied && applied <= erpSnapshotSequence;
}
