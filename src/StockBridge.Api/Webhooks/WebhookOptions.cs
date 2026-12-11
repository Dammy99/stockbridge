namespace StockBridge.Api.Webhooks;

public sealed class WebhookOptions
{
    public const long MaxBodyBytes = 1024 * 1024;

    public string ShopifySecret { get; set; } = string.Empty;

    public string ErpSecret { get; set; } = string.Empty;

    public static void Bind(WebhookOptions options, IConfiguration configuration)
    {
        options.ShopifySecret = configuration["Shopify:ClientSecret"] ?? string.Empty;
        options.ErpSecret = configuration["Erp:WebhookSecret"] ?? string.Empty;
    }
}
