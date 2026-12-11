namespace StockBridge.Core.Domain;

public sealed class JobRun
{
    private JobRun()
    {
    }

    public long Id { get; private set; }
    public JobKind Kind { get; private set; }
    public JobStatus Status { get; private set; }
    public JobTrigger Trigger { get; private set; }
    public DateTimeOffset RequestedAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }
    public string? BulkOperationId { get; private set; }
    public int ObjectCount { get; private set; }
    public string? Summary { get; private set; }
    public string? LastError { get; private set; }

    public bool IsActive => Status is JobStatus.Requested or JobStatus.Running;

    public static JobRun Request(JobKind kind, JobTrigger trigger, DateTimeOffset now) =>
        new()
        {
            Kind = kind,
            Trigger = trigger,
            Status = JobStatus.Requested,
            RequestedAt = now
        };

    public void Start(DateTimeOffset now)
    {
        Status = JobStatus.Running;
        StartedAt = now;
    }

    public void TrackBulkOperation(string bulkOperationId) => BulkOperationId = bulkOperationId;

    public void ReportProgress(int objectCount) => ObjectCount = objectCount;

    public void Succeed(string summary, DateTimeOffset now)
    {
        Status = JobStatus.Succeeded;
        Summary = summary;
        FinishedAt = now;
    }

    public void Fail(string error, DateTimeOffset now)
    {
        Status = JobStatus.Failed;
        LastError = error.Length <= 2000 ? error : error[..2000];
        FinishedAt = now;
    }
}
