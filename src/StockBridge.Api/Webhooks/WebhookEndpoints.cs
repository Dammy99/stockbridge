using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using StockBridge.Core.Domain;
using StockBridge.Core.Messaging;
using StockBridge.Core.Security;

namespace StockBridge.Api.Webhooks;

public static partial class WebhookEndpoints
{
    public static IEndpointRouteBuilder MapWebhooks(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/webhooks").WithTags("Webhooks").AllowAnonymous().DisableAntiforgery();
        group.MapPost("/shopify", ReceiveShopifyAsync).WithSummary("Receives Shopify webhooks");
        group.MapPost("/erp", ReceiveErpAsync).WithSummary("Receives ERP stock events");
        return app;
    }

    private static async Task<IResult> ReceiveShopifyAsync(
        HttpContext context,
        InboxWriter inbox,
        IOptions<WebhookOptions> options,
        TimeProvider clock,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(typeof(WebhookEndpoints));
        var body = await ReadBodyAsync(context, cancellationToken);
        if (body is null)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var headers = context.Request.Headers;
        if (!WebhookSignature.IsValid(body, options.Value.ShopifySecret, headers["X-Shopify-Hmac-Sha256"]))
        {
            LogInvalidSignature(logger, "Shopify");
            return Results.Unauthorized();
        }

        var topic = headers["X-Shopify-Topic"].ToString();
        var deliveryId = headers["X-Shopify-Webhook-Id"].ToString();
        if (string.IsNullOrWhiteSpace(deliveryId))
        {
            return Results.BadRequest("X-Shopify-Webhook-Id is required.");
        }

        if (!Topics.ShopifyWebhookTopics.Contains(topic))
        {
            LogIgnoredTopic(logger, topic);
            return Results.Ok();
        }

        string aggregateKey;
        try
        {
            aggregateKey = ShopifyAggregateKey(topic, body);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Results.BadRequest("Payload does not match the topic.");
        }

        var message = InboxMessage.Receive(
            MessageSource.Shopify,
            topic,
            deliveryId,
            aggregateKey,
            Encoding.UTF8.GetString(body),
            clock.GetUtcNow(),
            eventId: headers["X-Shopify-Event-Id"].ToString(),
            triggeredAt: ParseDate(headers["X-Shopify-Triggered-At"]),
            correlationId: deliveryId);

        var result = await inbox.WriteAsync(message, cancellationToken);
        if (result == InboxWriteResult.Duplicate)
        {
            LogDuplicate(logger, topic, deliveryId);
        }

        return Results.Ok();
    }

    private static async Task<IResult> ReceiveErpAsync(
        HttpContext context,
        InboxWriter inbox,
        IOptions<WebhookOptions> options,
        TimeProvider clock,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var logger = loggers.CreateLogger(typeof(WebhookEndpoints));
        var body = await ReadBodyAsync(context, cancellationToken);
        if (body is null)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        if (!WebhookSignature.IsValid(body, options.Value.ErpSecret, context.Request.Headers["X-Erp-Signature"]))
        {
            LogInvalidSignature(logger, "ERP");
            return Results.Unauthorized();
        }

        string sku;
        string eventId;
        try
        {
            using var document = JsonDocument.Parse(body);
            sku = document.RootElement.GetProperty("sku").GetString() ?? throw new InvalidOperationException();
            eventId = document.RootElement.GetProperty("eventId").GetString() ?? throw new InvalidOperationException();
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return Results.BadRequest("Payload is not an ERP stock event.");
        }

        var deliveryId = $"erp-{eventId}";
        var message = InboxMessage.Receive(
            MessageSource.Erp,
            Topics.ErpStockChanged,
            deliveryId,
            AggregateKeys.Sku(sku),
            Encoding.UTF8.GetString(body),
            clock.GetUtcNow(),
            eventId: eventId,
            correlationId: deliveryId);

        await inbox.WriteAsync(message, cancellationToken);
        return Results.Ok();
    }

    private static async Task<byte[]?> ReadBodyAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var sizeFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (sizeFeature is { IsReadOnly: false })
        {
            sizeFeature.MaxRequestBodySize = WebhookOptions.MaxBodyBytes;
        }

        if (context.Request.ContentLength > WebhookOptions.MaxBodyBytes)
        {
            return null;
        }

        using var buffer = new MemoryStream();
        try
        {
            await context.Request.Body.CopyToAsync(buffer, cancellationToken);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return null;
        }

        return buffer.Length > WebhookOptions.MaxBodyBytes ? null : buffer.ToArray();
    }

    private static string ShopifyAggregateKey(string topic, byte[] body)
    {
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        return topic switch
        {
            Topics.OrderCreated or Topics.OrderCancelled => AggregateKeys.Order(root.GetProperty("id").GetInt64()),
            Topics.ProductUpdated => AggregateKeys.Product(root.GetProperty("id").GetInt64()),
            Topics.InventoryLevelUpdated => AggregateKeys.InventoryItem(root.GetProperty("inventory_item_id").GetInt64()),
            _ => throw new InvalidOperationException($"Unsupported topic {topic}.")
        };
    }

    private static DateTimeOffset? ParseDate(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected {Source} webhook with an invalid signature")]
    private static partial void LogInvalidSignature(ILogger logger, string source);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ignored Shopify webhook with unsupported topic {Topic}")]
    private static partial void LogIgnoredTopic(ILogger logger, string topic);

    [LoggerMessage(Level = LogLevel.Information, Message = "Duplicate {Topic} delivery {DeliveryId} acknowledged without processing")]
    private static partial void LogDuplicate(ILogger logger, string topic, string deliveryId);
}
