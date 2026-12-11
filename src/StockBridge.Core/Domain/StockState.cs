namespace StockBridge.Core.Domain;

public sealed class StockState
{
    private StockState()
    {
    }

    public string Sku { get; private set; } = string.Empty;
    public int? ErpAvailable { get; private set; }
    public long ErpSequence { get; private set; }
    public DateTimeOffset? ErpUpdatedAt { get; private set; }
    public int? ShopifyAvailable { get; private set; }
    public DateTimeOffset? ShopifyUpdatedAt { get; private set; }
    public int? ExpectedShopifyAvailable { get; private set; }
    public DateTimeOffset? LastSyncedAt { get; private set; }
    public uint Version { get; private set; }

    public static StockState Create(string sku) => new() { Sku = sku };

    public bool ApplyErpSnapshot(int available, long sequence, DateTimeOffset occurredAt)
    {
        if (sequence <= ErpSequence)
        {
            return false;
        }

        ErpAvailable = available;
        ErpSequence = sequence;
        ErpUpdatedAt = occurredAt;
        return true;
    }

    public bool ApplyShopifyObservation(int available, DateTimeOffset observedAt)
    {
        if (ShopifyUpdatedAt is { } known && observedAt < known)
        {
            return false;
        }

        ShopifyAvailable = available;
        ShopifyUpdatedAt = observedAt;
        return true;
    }

    public void RecordShopifyWrite(int available, DateTimeOffset now)
    {
        ShopifyAvailable = available;
        ShopifyUpdatedAt = now;
        ExpectedShopifyAvailable = available;
        LastSyncedAt = now;
    }

    public void RecordInSync(int target, DateTimeOffset now)
    {
        ExpectedShopifyAvailable = target;
        LastSyncedAt = now;
    }
}
