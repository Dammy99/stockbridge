using System.ComponentModel.DataAnnotations;

namespace StockBridge.Infrastructure.Shopify;

public enum ShopifyMode
{
    Demo,
    Live
}

public sealed class ShopifyOptions
{
    public const string SectionName = "Shopify";

    public ShopifyMode Mode { get; set; } = ShopifyMode.Demo;

    [Required]
    public string ShopDomain { get; set; } = "stockbridge-demo.myshopify.com";

    public Uri? AdminBaseUrl { get; set; }

    [Required]
    public string ClientId { get; set; } = string.Empty;

    [Required]
    public string ClientSecret { get; set; } = string.Empty;

    [Required]
    public string ApiVersion { get; set; } = "2026-10";

    [Range(1, long.MaxValue)]
    public long LocationId { get; set; } = 1;

    public Uri? WebhookCallbackUrl { get; set; }

    public bool RegisterWebhooksOnStart { get; set; }

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public Uri BaseUri => Mode == ShopifyMode.Demo && AdminBaseUrl is not null ? AdminBaseUrl : new Uri($"https://{ShopDomain}");
}
