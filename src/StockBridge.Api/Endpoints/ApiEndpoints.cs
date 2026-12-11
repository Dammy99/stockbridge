using StockBridge.Api.Auth;
using StockBridge.Api.Dashboard;
using StockBridge.Core.Domain;

namespace StockBridge.Api.Endpoints;

public static class ApiEndpoints
{
    public static IEndpointRouteBuilder MapStockBridgeApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireAuthorization(DashboardAuth.ApiPolicy).DisableAntiforgery();

        api.MapGet("/overview", (DashboardQueries queries, CancellationToken ct) => queries.GetOverviewAsync(ct))
            .WithTags("Overview").WithSummary("Counters for the last 24 hours, queue depths and recent failures");

        var events = api.MapGroup("/events").WithTags("Events");
        events.MapGet("/", (DashboardQueries queries, string? queue = null, MessageStatus? status = null, string? search = null, int page = 1, int pageSize = 25, CancellationToken ct = default) =>
            queries.GetEventsAsync(new EventFilter(ParseQueue(queue) ?? QueueName.Inbox, status, search, page, pageSize), ct))
            .WithSummary("Pages through inbox or outbox messages");
        events.MapGet("/{queue}/{id:long}", async (string queue, long id, DashboardQueries queries, CancellationToken ct) =>
            ParseQueue(queue) is { } name && await queries.GetEventAsync(name, id, ct) is { } details ? Results.Ok(details) : Results.NotFound())
            .WithSummary("Message details with payload");
        events.MapPost("/{queue}/{id:long}/retry", async (string queue, long id, DashboardActions actions, CancellationToken ct) =>
            ParseQueue(queue) is not { } name ? Results.NotFound()
            : await actions.RetryAsync(name, id, ct) ? Results.Accepted() : Results.Conflict())
            .WithSummary("Requeues a dead-lettered, parked or pending message");

        var jobs = api.MapGroup("/jobs").WithTags("Jobs");
        jobs.MapGet("/", (DashboardQueries queries, CancellationToken ct) => queries.GetJobsAsync(ct));
        jobs.MapGet("/{id:long}", async (long id, DashboardQueries queries, CancellationToken ct) =>
            await queries.GetJobAsync(id, ct) is { } job ? Results.Ok(job) : Results.NotFound());
        jobs.MapPost("/import", (DashboardActions actions, CancellationToken ct) => RequestAsync(actions, JobKind.Import, ct))
            .WithSummary("Starts a bulk catalog import");
        jobs.MapPost("/reconcile", (DashboardActions actions, CancellationToken ct) => RequestAsync(actions, JobKind.Reconcile, ct))
            .WithSummary("Starts a reconciliation of stock and orders");

        var inventory = api.MapGroup("/inventory").WithTags("Inventory");
        inventory.MapGet("/", (DashboardQueries queries, CancellationToken ct) => queries.GetInventoryAsync(ct))
            .WithSummary("Per-SKU stock in the ERP and Shopify with reservations and sync state");
        inventory.MapGet("/drift", (DashboardQueries queries, bool openOnly = true, CancellationToken ct = default) => queries.GetDriftsAsync(openOnly, ct))
            .WithSummary("Unexplained differences between Shopify and the expected stock");

        api.MapGet("/analytics", (DashboardQueries queries, CancellationToken ct) => queries.GetAnalyticsAsync(ct))
            .WithTags("Analytics").WithSummary("Revenue by product and ABC classes");

        return app;
    }

    private static QueueName? ParseQueue(string? value) =>
        Enum.TryParse<QueueName>(value, ignoreCase: true, out var queue) ? queue : null;

    private static async Task<IResult> RequestAsync(DashboardActions actions, JobKind kind, CancellationToken ct)
    {
        var (run, created) = await actions.RequestJobAsync(kind, ct);
        return created
            ? Results.Accepted($"/api/jobs/{run.Id}", new { run.Id, run.Kind, run.Status })
            : Results.Conflict(new { error = $"A {kind} job is already active.", run.Id });
    }
}
