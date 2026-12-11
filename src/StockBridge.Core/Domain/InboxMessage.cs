namespace StockBridge.Core.Domain;

public sealed class InboxMessage : QueuedMessage
{
    private InboxMessage()
    {
    }

    public MessageSource Source { get; private set; }
    public string Topic { get; private set; } = string.Empty;
    public string DeliveryId { get; private set; } = string.Empty;
    public string? EventId { get; private set; }
    public DateTimeOffset? TriggeredAt { get; private set; }
    public int DuplicateCount { get; private set; }

    public static InboxMessage Receive(
        MessageSource source,
        string topic,
        string deliveryId,
        string aggregateKey,
        string payload,
        DateTimeOffset now,
        string? eventId = null,
        DateTimeOffset? triggeredAt = null,
        string? correlationId = null,
        DateTimeOffset? notBefore = null) =>
        new()
        {
            Source = source,
            Topic = topic,
            DeliveryId = deliveryId,
            AggregateKey = aggregateKey,
            Payload = payload,
            EventId = eventId,
            TriggeredAt = triggeredAt,
            CorrelationId = correlationId ?? deliveryId,
            CreatedAt = now,
            NextAttemptAt = notBefore ?? now
        };
}
