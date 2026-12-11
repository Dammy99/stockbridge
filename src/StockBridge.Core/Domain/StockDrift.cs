namespace StockBridge.Core.Domain;

public sealed class StockDrift
{
    private StockDrift()
    {
    }

    public long Id { get; private set; }
    public string Sku { get; private set; } = string.Empty;
    public int Expected { get; private set; }
    public int Actual { get; private set; }
    public DateTimeOffset DetectedAt { get; private set; }
    public DateTimeOffset LastSeenAt { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }

    public bool IsOpen => ResolvedAt is null;

    public static StockDrift Detect(string sku, int expected, int actual, DateTimeOffset now) =>
        new()
        {
            Sku = sku,
            Expected = expected,
            Actual = actual,
            DetectedAt = now,
            LastSeenAt = now
        };

    public void Observe(int expected, int actual, DateTimeOffset now)
    {
        Expected = expected;
        Actual = actual;
        LastSeenAt = now;
    }

    public void Resolve(DateTimeOffset now) => ResolvedAt ??= now;
}
