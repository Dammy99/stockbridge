namespace StockBridge.Simulator.Shop;

public sealed class SimulatorOptions
{
    public const string SectionName = "Simulator";

    public string ShopDomain { get; set; } = "stockbridge-demo.myshopify.com";
    public string ClientId { get; set; } = "demo-client-id";
    public string ClientSecret { get; set; } = "demo-client-secret";
    public string ApiVersion { get; set; } = "2026-10";
    public long LocationId { get; set; } = 1;
    public Uri? WebhookUrl { get; set; }
    public double ThrottleMaximum { get; set; } = 1000;
    public double ThrottleRestoreRate { get; set; } = 50;
    public TimeSpan BulkOperationDuration { get; set; } = TimeSpan.FromSeconds(2);
    public int WebhookConcurrency { get; set; } = 4;
}
