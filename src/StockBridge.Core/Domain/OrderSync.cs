namespace StockBridge.Core.Domain;

public sealed class OrderSync
{
    private readonly List<OrderLine> _lines = [];

    private OrderSync()
    {
    }

    public long ShopifyOrderId { get; private set; }
    public string OrderName { get; private set; } = string.Empty;
    public string? ErpOrderId { get; private set; }
    public OrderSyncStatus Status { get; private set; }
    public decimal Total { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public DateTimeOffset ShopifyCreatedAt { get; private set; }
    public DateTimeOffset ShopifyUpdatedAt { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public IReadOnlyList<OrderLine> Lines => _lines;

    public static OrderSync Receive(
        long shopifyOrderId,
        string orderName,
        decimal total,
        string currency,
        DateTimeOffset shopifyCreatedAt,
        DateTimeOffset shopifyUpdatedAt,
        IEnumerable<OrderLine> lines,
        DateTimeOffset now)
    {
        var order = new OrderSync
        {
            ShopifyOrderId = shopifyOrderId,
            OrderName = orderName,
            Total = total,
            Currency = currency,
            ShopifyCreatedAt = shopifyCreatedAt,
            ShopifyUpdatedAt = shopifyUpdatedAt,
            CreatedAt = now,
            UpdatedAt = now
        };
        order._lines.AddRange(lines);
        order.Status = order._lines.Count == 0 ? OrderSyncStatus.Skipped : OrderSyncStatus.Received;
        return order;
    }

    public bool IsCancellationRequested => Status is OrderSyncStatus.CancelRequested or OrderSyncStatus.Cancelled;

    public void MarkSentToErp(string erpOrderId, DateTimeOffset now)
    {
        ErpOrderId = erpOrderId;
        if (Status == OrderSyncStatus.Received)
        {
            Status = OrderSyncStatus.SentToErp;
        }

        UpdatedAt = now;
    }

    public void RequestCancellation(DateTimeOffset cancelledAt, DateTimeOffset shopifyUpdatedAt, DateTimeOffset now)
    {
        CancelledAt = cancelledAt;
        ShopifyUpdatedAt = shopifyUpdatedAt > ShopifyUpdatedAt ? shopifyUpdatedAt : ShopifyUpdatedAt;
        Status = Status == OrderSyncStatus.Skipped ? OrderSyncStatus.Cancelled : OrderSyncStatus.CancelRequested;
        UpdatedAt = now;
    }

    public void MarkCancelled(DateTimeOffset now)
    {
        Status = OrderSyncStatus.Cancelled;
        UpdatedAt = now;
    }

    public void MarkFailed(DateTimeOffset now)
    {
        Status = OrderSyncStatus.Failed;
        UpdatedAt = now;
    }
}

public sealed record OrderLine(string Sku, string Title, int Quantity, decimal UnitPrice);
