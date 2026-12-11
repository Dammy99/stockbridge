using StockBridge.Simulator.Shop;

namespace StockBridge.Simulator.Endpoints;

public sealed record OrderLineRequest(string Sku, int Quantity);

public sealed record PlaceOrderRequest(IReadOnlyList<OrderLineRequest>? Lines, bool Silent = false);

public sealed record AdjustStockRequest(string Sku, int Delta);

public sealed record BurstRequest(int Count = 500, int Seconds = 60);

public static class SimulationEndpoints
{
    public static IEndpointRouteBuilder MapSimulation(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/simulate").WithTags("Simulation");

        group.MapGet("/state", (ShopState state, WebhookSender webhooks) => Results.Ok(new
        {
            variants = state.Variants.Select(v => new { v.Sku, v.Title, v.InventoryItemId, v.Available }),
            orders = state.Orders.Take(50).Select(o => new { o.Id, o.Name, o.CreatedAt, o.CancelledAt, o.Total, lines = o.Lines.Count }),
            deliveries = webhooks.History.Take(50).Select(d => new { d.WebhookId, d.Topic, d.StatusCode, d.TriggeredAt, d.ValidSignature })
        }));

        group.MapPost("/orders", (PlaceOrderRequest? request, ShopOperations shop) =>
        {
            var lines = request?.Lines?.Select(l => (l.Sku, l.Quantity)).ToList();
            var order = shop.PlaceOrder(lines, request?.Silent ?? false);
            return order is null ? Results.UnprocessableEntity(new { error = "No sellable stock for the requested lines." }) : Results.Ok(Summary(order));
        });

        group.MapPost("/orders/{id:long}/cancel", (long id, ShopOperations shop) =>
            shop.CancelOrder(id) is { } order ? Results.Ok(Summary(order)) : Results.NotFound());

        group.MapPost("/orders/{id:long}/deliver", (long id, ShopOperations shop, ShopState state) =>
        {
            var order = state.FindOrder(id);
            if (order is null)
            {
                return Results.NotFound();
            }

            shop.DeliverOrderCreated(order);
            return Results.Ok(Summary(order));
        });

        group.MapPost("/orders/out-of-order", async (ShopOperations shop, ShopState state, CancellationToken ct) =>
        {
            var order = shop.PlaceOrder(null, deliverCreate: false);
            if (order is null)
            {
                return Results.UnprocessableEntity();
            }

            shop.CancelOrder(order.Id);
            await Task.Delay(TimeSpan.FromSeconds(2), ct);
            shop.DeliverOrderCreated(state.FindOrder(order.Id)!);
            return Results.Ok(Summary(order));
        });

        group.MapPost("/stock", (AdjustStockRequest request, ShopOperations shop) =>
            shop.AdjustStock(request.Sku, request.Delta) is { } change
                ? Results.Ok(new { change.Variant.Sku, change.Before, change.After })
                : Results.NotFound());

        group.MapPost("/products/{id:long}/touch", (long id, ShopOperations shop) =>
            shop.TouchProduct(id) is { } product ? Results.Ok(new { product.Id, product.Title }) : Results.NotFound());

        group.MapPost("/products/touch-all", (ShopState state, ShopOperations shop) =>
        {
            foreach (var product in state.Products)
            {
                shop.TouchProduct(product.Id);
            }

            return Results.Ok(new { products = state.Products.Count });
        });

        group.MapPost("/duplicate", (WebhookSender webhooks) =>
            webhooks.ResendLast() is { } delivery ? Results.Ok(new { delivery.WebhookId, delivery.Topic }) : Results.NotFound());

        group.MapPost("/bad-signature", (ShopState state, WebhookSender webhooks) =>
        {
            var order = state.Orders.FirstOrDefault();
            var payload = order is null ? new { id = 1 } : WebhookPayloads.Order(order);
            var delivery = webhooks.Enqueue(ShopOperations.OrderCreated, payload, validSignature: false);
            return Results.Ok(new { delivery.WebhookId });
        });

        group.MapPost("/burst", (BurstRequest? request, BurstRunner burst) =>
        {
            var settings = request ?? new BurstRequest();
            return burst.TryStart(settings.Count, TimeSpan.FromSeconds(settings.Seconds))
                ? Results.Accepted(value: new { settings.Count, settings.Seconds })
                : Results.Conflict(new { error = "A burst is already running." });
        });

        group.MapPost("/reset", (ShopState state) =>
        {
            state.Reset();
            return Results.NoContent();
        });

        return app;
    }

    private static object Summary(ShopOrder order) => new
    {
        order.Id,
        order.Name,
        order.Total,
        order.CancelledAt,
        lines = order.Lines.Select(l => new { l.Sku, l.Quantity })
    };
}
