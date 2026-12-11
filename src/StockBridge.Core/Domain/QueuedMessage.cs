namespace StockBridge.Core.Domain;

public abstract class QueuedMessage
{
    private const int MaxErrorLength = 2000;

    public long Id { get; protected set; }
    public string AggregateKey { get; protected set; } = string.Empty;
    public string? Payload { get; protected set; }
    public string? CorrelationId { get; protected set; }
    public MessageStatus Status { get; protected set; } = MessageStatus.Pending;
    public int Attempts { get; protected set; }
    public DateTimeOffset CreatedAt { get; protected set; }
    public DateTimeOffset NextAttemptAt { get; protected set; }
    public DateTimeOffset? LockedUntil { get; protected set; }
    public DateTimeOffset? ProcessedAt { get; protected set; }
    public string? LastError { get; protected set; }

    public bool IsFinal => Status is MessageStatus.Done or MessageStatus.DeadLettered;

    public void MarkDone(DateTimeOffset now)
    {
        Status = MessageStatus.Done;
        ProcessedAt = now;
        LockedUntil = null;
        LastError = null;
    }

    public void ScheduleRetry(DateTimeOffset now, TimeSpan delay, string error)
    {
        Status = MessageStatus.Pending;
        NextAttemptAt = now + delay;
        LockedUntil = null;
        LastError = Truncate(error);
    }

    public void Park(DateTimeOffset now, TimeSpan delay, string reason)
    {
        Status = MessageStatus.Parked;
        NextAttemptAt = now + delay;
        LockedUntil = null;
        LastError = Truncate(reason);
    }

    public void DeadLetter(DateTimeOffset now, string error)
    {
        Status = MessageStatus.DeadLettered;
        ProcessedAt = now;
        LockedUntil = null;
        LastError = Truncate(error);
    }

    public void RequeueManually(DateTimeOffset now)
    {
        Status = MessageStatus.Pending;
        Attempts = 0;
        NextAttemptAt = now;
        ProcessedAt = null;
        LockedUntil = null;
    }

    public void PurgePayload() => Payload = null;

    private static string Truncate(string value) =>
        value.Length <= MaxErrorLength ? value : value[..MaxErrorLength];
}
