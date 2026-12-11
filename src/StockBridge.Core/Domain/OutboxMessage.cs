namespace StockBridge.Core.Domain;

public sealed class OutboxMessage : QueuedMessage
{
    private OutboxMessage()
    {
    }

    public OutboxTarget Target { get; private set; }
    public string Type { get; private set; } = string.Empty;
    public string IdempotencyKey { get; private set; } = string.Empty;

    public static OutboxMessage Create(
        OutboxTarget target,
        string type,
        string aggregateKey,
        string idempotencyKey,
        string payload,
        DateTimeOffset now,
        string? correlationId) =>
        new()
        {
            Target = target,
            Type = type,
            AggregateKey = aggregateKey,
            IdempotencyKey = idempotencyKey,
            Payload = payload,
            CorrelationId = correlationId,
            CreatedAt = now,
            NextAttemptAt = now
        };
}
