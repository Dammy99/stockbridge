namespace StockBridge.Core;

public sealed class SyncOptions
{
    public const string SectionName = "Sync";

    public int MaxAttempts { get; set; } = 8;
    public TimeSpan BaseRetryDelay { get; set; } = TimeSpan.FromSeconds(2);
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan ParkDelay { get; set; } = TimeSpan.FromSeconds(10);
    public TimeSpan ParkTimeout { get; set; } = TimeSpan.FromMinutes(10);
    public TimeSpan DriftGracePeriod { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan StockMismatchDelay { get; set; } = TimeSpan.FromSeconds(5);
    public int StockMismatchDeferrals { get; set; } = 3;
    public TimeSpan ReconcileInterval { get; set; } = TimeSpan.FromMinutes(15);
    public TimeSpan PayloadRetention { get; set; } = TimeSpan.FromDays(30);
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(60);
    public TimeSpan IdlePollInterval { get; set; } = TimeSpan.FromMilliseconds(500);
    public int BatchSize { get; set; } = 32;
    public int MaxParallelism { get; set; } = 8;
}
