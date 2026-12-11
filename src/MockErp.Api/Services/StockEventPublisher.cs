using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MockErp.Api.Data;

namespace MockErp.Api.Services;

public sealed partial class StockEventPublisher(
    IDbContextFactory<ErpDbContext> factory,
    IHttpClientFactory httpClientFactory,
    FailModeState failMode,
    IConfiguration configuration,
    TimeProvider clock,
    ILogger<StockEventPublisher> logger) : BackgroundService
{
    public const string HttpClientName = "stockbridge-webhooks";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(300);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var target = configuration.GetValue<Uri>("Erp:WebhookUrl");
        var secret = configuration["Erp:WebhookSecret"] ?? string.Empty;
        if (target is null)
        {
            LogNoTarget();
            return;
        }

        using var timer = new PeriodicTimer(PollInterval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            if (failMode.Mode == FailureMode.Unavailable)
            {
                continue;
            }

            try
            {
                await PublishPendingAsync(target, secret, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPublishFailed(ex);
            }
        }
    }

    private async Task PublishPendingAsync(Uri target, string secret, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var pending = await db.StockEvents
            .Where(e => e.DeliveredAt == null && e.NextAttemptAt <= now)
            .OrderBy(e => e.Id)
            .Take(50)
            .ToListAsync(cancellationToken);

        var http = httpClientFactory.CreateClient(HttpClientName);
        foreach (var stockEvent in pending)
        {
            var body = JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    eventId = stockEvent.EventId.ToString(),
                    sku = stockEvent.Sku,
                    available = stockEvent.Available,
                    sequence = stockEvent.Sequence,
                    occurredAt = stockEvent.OccurredAt
                },
                Json);

            using var request = new HttpRequestMessage(HttpMethod.Post, target) { Content = new ByteArrayContent(body) };
            request.Content.Headers.ContentType = new("application/json");
            request.Headers.Add("X-Erp-Event-Id", stockEvent.EventId.ToString());
            request.Headers.Add("X-Erp-Signature", Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body)));

            try
            {
                using var response = await http.SendAsync(request, cancellationToken);
                if (response.IsSuccessStatusCode)
                {
                    stockEvent.DeliveredAt = clock.GetUtcNow();
                    continue;
                }

                LogRejected(stockEvent.EventId, (int)response.StatusCode);
            }
            catch (HttpRequestException ex)
            {
                LogUnreachable(ex, stockEvent.EventId);
            }

            stockEvent.Attempts++;
            stockEvent.NextAttemptAt = clock.GetUtcNow() + TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, stockEvent.Attempts)));
            break;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Erp:WebhookUrl is not configured; stock events are not published")]
    private partial void LogNoTarget();

    [LoggerMessage(Level = LogLevel.Error, Message = "Publishing stock events failed")]
    private partial void LogPublishFailed(Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stock event {EventId} rejected with {StatusCode}")]
    private partial void LogRejected(Guid eventId, int statusCode);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Stock event {EventId} could not be delivered")]
    private partial void LogUnreachable(Exception exception, Guid eventId);
}
