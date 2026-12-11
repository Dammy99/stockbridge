using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace StockBridge.Simulator.Shop;

public sealed partial class WebhookSender(
    IHttpClientFactory httpClientFactory,
    IOptions<SimulatorOptions> options,
    TimeProvider clock,
    ILogger<WebhookSender> logger) : BackgroundService
{
    public const string HttpClientName = "stockbridge-webhooks";
    private const int HistorySize = 200;

    private readonly Channel<WebhookDelivery> _queue = Channel.CreateUnbounded<WebhookDelivery>();
    private readonly ConcurrentQueue<WebhookDelivery> _history = new();
    private int _pending;

    public IReadOnlyList<WebhookDelivery> History => [.. _history.Reverse()];

    public int PendingCount => Volatile.Read(ref _pending);

    public WebhookDelivery Enqueue(string topic, object payload, bool validSignature = true)
    {
        var delivery = new WebhookDelivery(
            Guid.NewGuid().ToString(),
            Guid.NewGuid().ToString(),
            topic,
            JsonSerializer.SerializeToUtf8Bytes(payload, WebhookPayloads.Json),
            clock.GetUtcNow(),
            validSignature);

        Interlocked.Increment(ref _pending);
        _queue.Writer.TryWrite(delivery);
        return delivery;
    }

    public WebhookDelivery? ResendLast()
    {
        var last = _history.LastOrDefault(d => d.ValidSignature);
        if (last is null)
        {
            return null;
        }

        var copy = last with { StatusCode = null, DeliveredAt = null };
        Interlocked.Increment(ref _pending);
        _queue.Writer.TryWrite(copy);
        return copy;
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, Math.Max(1, options.Value.WebhookConcurrency)).Select(_ => ConsumeAsync(stoppingToken)));

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        await foreach (var delivery in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await DeliverAsync(delivery, stoppingToken);
            }
            finally
            {
                Interlocked.Decrement(ref _pending);
            }
        }
    }

    private async Task DeliverAsync(WebhookDelivery delivery, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        Remember(delivery);
        if (settings.WebhookUrl is null)
        {
            LogNoTarget(delivery.Topic);
            return;
        }

        var secret = delivery.ValidSignature ? settings.ClientSecret : "not-the-real-secret";
        using var request = new HttpRequestMessage(HttpMethod.Post, settings.WebhookUrl)
        {
            Content = new ByteArrayContent(delivery.Body)
        };

        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("X-Shopify-Topic", delivery.Topic);
        request.Headers.Add("X-Shopify-Hmac-Sha256", Sign(delivery.Body, secret));
        request.Headers.Add("X-Shopify-Shop-Domain", settings.ShopDomain);
        request.Headers.Add("X-Shopify-API-Version", settings.ApiVersion);
        request.Headers.Add("X-Shopify-Webhook-Id", delivery.WebhookId);
        request.Headers.Add("X-Shopify-Event-Id", delivery.EventId);
        request.Headers.Add("X-Shopify-Triggered-At", delivery.TriggeredAt.ToString("O", CultureInfo.InvariantCulture));

        try
        {
            var http = httpClientFactory.CreateClient(HttpClientName);
            using var response = await http.SendAsync(request, cancellationToken);
            delivery.StatusCode = (int)response.StatusCode;
        }
        catch (HttpRequestException ex)
        {
            LogDeliveryFailed(ex, delivery.Topic);
        }

        delivery.DeliveredAt = clock.GetUtcNow();
    }

    private void Remember(WebhookDelivery delivery)
    {
        _history.Enqueue(delivery);
        while (_history.Count > HistorySize && _history.TryDequeue(out _))
        {
        }
    }

    private static string Sign(byte[] body, string secret) =>
        Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    [LoggerMessage(Level = LogLevel.Warning, Message = "Simulator:WebhookUrl is not configured; {Topic} not delivered")]
    private partial void LogNoTarget(string topic);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Delivery of {Topic} failed")]
    private partial void LogDeliveryFailed(Exception exception, string topic);
}
