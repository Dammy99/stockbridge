using Microsoft.Extensions.Options;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Messaging;
using StockBridge.Infrastructure.Shopify;

namespace StockBridge.Worker.Services;

public sealed partial class WebhookRegistration(
    IServiceScopeFactory scopes,
    IOptions<ShopifyOptions> options,
    TimeProvider clock,
    ILogger<WebhookRegistration> logger) : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = options.Value;
        if (!settings.RegisterWebhooksOnStart)
        {
            return;
        }

        if (settings.WebhookCallbackUrl is not { } callback)
        {
            LogMissingCallback();
            return;
        }

        for (var attempt = 1; attempt <= 5 && !stoppingToken.IsCancellationRequested; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var shopify = scope.ServiceProvider.GetRequiredService<IShopifyClient>();
                var created = await shopify.EnsureWebhooksAsync(callback, Topics.ShopifyWebhookTopics, stoppingToken);
                LogRegistered(callback, created.Count == 0 ? "none (already registered)" : string.Join(", ", created));
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(ex, attempt);
                await Task.Delay(RetryDelay, clock, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Shopify:RegisterWebhooksOnStart is on but Shopify:WebhookCallbackUrl is empty")]
    private partial void LogMissingCallback();

    [LoggerMessage(Level = LogLevel.Information, Message = "Webhooks for {Callback} ensured; created: {Created}")]
    private partial void LogRegistered(Uri callback, string created);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Webhook registration attempt {Attempt} failed")]
    private partial void LogFailed(Exception exception, int attempt);
}
