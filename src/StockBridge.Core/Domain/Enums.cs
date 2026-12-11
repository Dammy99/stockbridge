namespace StockBridge.Core.Domain;

public enum MessageSource
{
    Shopify,
    Erp,
    Internal,
    Reconciliation
}

public enum MessageStatus
{
    Pending,
    Processing,
    Parked,
    Done,
    DeadLettered
}

public enum OutboxTarget
{
    Erp,
    Shopify
}

public enum OrderSyncStatus
{
    Received,
    SentToErp,
    CancelRequested,
    Cancelled,
    Skipped,
    Failed
}

public enum JobKind
{
    Import,
    Reconcile
}

public enum JobStatus
{
    Requested,
    Running,
    Succeeded,
    Failed
}

public enum JobTrigger
{
    Manual,
    Scheduled
}
