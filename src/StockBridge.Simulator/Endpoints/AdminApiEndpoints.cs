using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;
using StockBridge.Simulator.Shop;

namespace StockBridge.Simulator.Endpoints;

public static class AdminApiEndpoints
{
    public static IEndpointRouteBuilder MapShopifyAdminApi(this IEndpointRouteBuilder app)
    {
        app.MapPost("/admin/oauth/access_token", IssueTokenAsync).WithTags("Shopify Admin API").DisableAntiforgery();
        app.MapPost("/admin/api/{version}/graphql.json", ExecuteAsync).WithTags("Shopify Admin API");
        app.MapGet("/bulk/{id}.jsonl", (string id, AdminGraphQl graphQl) =>
            graphQl.BulkContent($"gid://shopify/BulkOperation/{id}") is { } content
                ? Results.Text(content, "application/jsonl", Encoding.UTF8)
                : Results.NotFound())
            .WithTags("Shopify Admin API");

        return app;
    }

    private static async Task<IResult> IssueTokenAsync(HttpRequest request, ShopState state, IOptions<SimulatorOptions> options)
    {
        var form = await request.ReadFormAsync();
        var settings = options.Value;
        if (form["grant_type"] != "client_credentials"
            || form["client_id"] != settings.ClientId
            || form["client_secret"] != settings.ClientSecret)
        {
            return Results.Json(new { error = "invalid_client" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        return Results.Json(new
        {
            access_token = state.IssueToken(),
            scope = "read_products,read_orders,read_inventory,write_inventory,read_locations",
            expires_in = 86_399
        });
    }

    private static async Task<IResult> ExecuteAsync(
        string version,
        HttpRequest request,
        ShopState state,
        AdminGraphQl graphQl,
        IOptions<SimulatorOptions> options)
    {
        if (!state.IsValidToken(request.Headers["X-Shopify-Access-Token"]))
        {
            return Results.Json(new { errors = "[API] Invalid API key or access token (unrecognized login or wrong password)" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        if (version != options.Value.ApiVersion)
        {
            return Results.NotFound();
        }

        var body = await JsonNode.ParseAsync(request.Body);
        var operationName = body?["operationName"]?.GetValue<string>();
        var variables = body?["variables"]?.AsObject() ?? [];
        var publicBase = new Uri($"{request.Scheme}://{request.Host}");

        return Results.Json(graphQl.Execute(operationName, variables, publicBase));
    }
}
