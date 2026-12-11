using System.Globalization;
using Microsoft.EntityFrameworkCore;
using MockErp.Api.Data;
using MockErp.Api.Services;

namespace MockErp.Api.Endpoints;

public sealed record StockItemResponse(string Sku, int Available, long Sequence, DateTimeOffset UpdatedAt);

public sealed record StockPageResponse(IReadOnlyList<StockItemResponse> Items, bool HasMore);

public sealed record SetStockRequest(int Available);

public sealed record CreateOrderRequest(string ExternalId, string Reference, IReadOnlyList<CreateOrderLine> Lines);

public sealed record CreateOrderLine(string Sku, int Quantity, decimal UnitPrice);

public sealed record OrderResponse(string OrderId, string Status, long StockSequence, IReadOnlyDictionary<string, long> SkuSequences);

public sealed record FailModeRequest(FailureMode Mode);

public static class ErpEndpoints
{
    public static IEndpointRouteBuilder MapErpEndpoints(this IEndpointRouteBuilder app)
    {
        var stock = app.MapGroup("/api/stock").WithTags("Stock");
        stock.MapGet("/", GetStockAsync);
        stock.MapPut("/{sku}", SetStockAsync);

        var orders = app.MapGroup("/api/orders").WithTags("Orders");
        orders.MapGet("/", ListOrdersAsync);
        orders.MapPost("/", CreateOrderAsync);
        orders.MapPost("/{id}/cancel", CancelOrderAsync);

        var admin = app.MapGroup("/admin").WithTags("Admin");
        admin.MapGet("/fail-mode", (FailModeState state) => Results.Ok(new FailModeRequest(state.Mode)));
        admin.MapPost("/fail-mode", (FailModeRequest request, FailModeState state) =>
        {
            state.Mode = request.Mode;
            return Results.Ok(new FailModeRequest(state.Mode));
        });
        admin.MapPost("/reset", async (CatalogSeeder seeder, CancellationToken ct) =>
        {
            await seeder.ResetAsync(ct);
            return Results.NoContent();
        });

        return app;
    }

    private static async Task<IResult> GetStockAsync(
        ErpDbContext db,
        string? sku,
        int page = 1,
        int pageSize = 100,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(sku))
        {
            var item = await db.Stock.AsNoTracking().FirstOrDefaultAsync(s => s.Sku == sku, cancellationToken);
            return item is null ? Results.NotFound() : Results.Ok(ToResponse(item));
        }

        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 1000);
        var items = await db.Stock.AsNoTracking()
            .OrderBy(s => s.Sku)
            .Skip((page - 1) * pageSize)
            .Take(pageSize + 1)
            .ToListAsync(cancellationToken);

        return Results.Ok(new StockPageResponse([.. items.Take(pageSize).Select(ToResponse)], items.Count > pageSize));
    }

    private static async Task<IResult> SetStockAsync(
        string sku,
        SetStockRequest request,
        ErpDbContext db,
        StockLedger ledger,
        CancellationToken cancellationToken)
    {
        await ledger.SetAsync(sku, request.Available, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var item = await db.Stock.AsNoTracking().FirstAsync(s => s.Sku == sku, cancellationToken);
        return Results.Ok(ToResponse(item));
    }

    private static async Task<IResult> ListOrdersAsync(ErpDbContext db, int take = 50, CancellationToken cancellationToken = default) =>
        Results.Ok(await db.Orders.AsNoTracking()
            .OrderByDescending(o => o.CreatedAt)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(cancellationToken));

    private static Task<IResult> CreateOrderAsync(
        HttpContext context,
        CreateOrderRequest request,
        ErpDbContext db,
        StockLedger ledger,
        Idempotency idempotency,
        TimeProvider clock,
        CancellationToken cancellationToken) =>
        idempotency.ExecuteAsync(context, request, async ct =>
        {
            if (request.Lines.Count == 0 || request.Lines.Any(l => l.Quantity <= 0 || string.IsNullOrWhiteSpace(l.Sku)))
            {
                return new OperationResult(StatusCodes.Status400BadRequest, new { error = "Every line needs a SKU and a positive quantity." });
            }

            var existing = await db.Orders.FirstOrDefaultAsync(o => o.ExternalId == request.ExternalId, ct);
            if (existing is not null)
            {
                return new OperationResult(StatusCodes.Status200OK, ToResponse(existing));
            }

            var skuSequences = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var line in request.Lines)
            {
                skuSequences[line.Sku] = await ledger.AdjustAsync(line.Sku, -line.Quantity, ct);
            }

            var number = await db.NextOrderNumberAsync(ct);
            var order = new SalesOrder
            {
                Id = string.Create(CultureInfo.InvariantCulture, $"SO-{number:D6}"),
                ExternalId = request.ExternalId,
                Reference = request.Reference,
                Status = SalesOrderStatus.Open,
                CreatedAt = clock.GetUtcNow(),
                StockSequence = skuSequences.Values.Max(),
                SkuSequences = skuSequences,
                Lines = [.. request.Lines.Select(l => new SalesOrderLine { Sku = l.Sku, Quantity = l.Quantity, UnitPrice = l.UnitPrice })]
            };

            db.Orders.Add(order);
            await db.SaveChangesAsync(ct);
            return new OperationResult(StatusCodes.Status201Created, ToResponse(order));
        }, cancellationToken);

    private static Task<IResult> CancelOrderAsync(
        HttpContext context,
        string id,
        ErpDbContext db,
        StockLedger ledger,
        Idempotency idempotency,
        TimeProvider clock,
        CancellationToken cancellationToken) =>
        idempotency.ExecuteAsync(context, new { id }, async ct =>
        {
            var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == id, ct);
            if (order is null)
            {
                return new OperationResult(StatusCodes.Status404NotFound, new { error = $"Order {id} not found." });
            }

            if (order.Status == SalesOrderStatus.Cancelled)
            {
                return new OperationResult(StatusCodes.Status200OK, ToResponse(order));
            }

            var skuSequences = new Dictionary<string, long>(StringComparer.Ordinal);
            foreach (var line in order.Lines)
            {
                skuSequences[line.Sku] = await ledger.AdjustAsync(line.Sku, line.Quantity, ct);
            }

            order.Status = SalesOrderStatus.Cancelled;
            order.CancelledAt = clock.GetUtcNow();
            order.StockSequence = skuSequences.Values.Max();
            order.SkuSequences = skuSequences;
            await db.SaveChangesAsync(ct);
            return new OperationResult(StatusCodes.Status200OK, ToResponse(order));
        }, cancellationToken);

    private static StockItemResponse ToResponse(StockItem item) => new(item.Sku, item.Available, item.Sequence, item.UpdatedAt);

    private static OrderResponse ToResponse(SalesOrder order) => new(order.Id, order.Status.ToString(), order.StockSequence, order.SkuSequences);
}
