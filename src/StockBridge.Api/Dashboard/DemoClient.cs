using System.Net.Http.Json;
using System.Text.Json;

namespace StockBridge.Api.Dashboard;

public sealed class DemoOptions
{
    public const string SectionName = "Demo";

    public Uri? SimulatorUrl { get; set; }

    public Uri? ErpUrl { get; set; }

    public bool IsEnabled => SimulatorUrl is not null && ErpUrl is not null;
}

public sealed record DemoResult(bool Success, string Message);

public sealed class DemoClient(IHttpClientFactory httpClientFactory)
{
    public const string SimulatorClient = "demo-simulator";
    public const string ErpClient = "demo-erp";

    public Task<DemoResult> PlaceOrderAsync(bool silent, CancellationToken cancellationToken) =>
        SendAsync(SimulatorClient, HttpMethod.Post, "simulate/orders", new { silent }, silent ? "Order placed without webhooks (lost)" : "Order placed", cancellationToken);

    public async Task<DemoResult> CancelLatestOrderAsync(CancellationToken cancellationToken)
    {
        var http = httpClientFactory.CreateClient(SimulatorClient);
        var state = await http.GetFromJsonAsync<JsonElement>("simulate/state", cancellationToken);
        var latest = state.GetProperty("orders").EnumerateArray()
            .FirstOrDefault(o => o.GetProperty("cancelledAt").ValueKind == JsonValueKind.Null);

        if (latest.ValueKind == JsonValueKind.Undefined)
        {
            return new DemoResult(false, "There is no open order to cancel.");
        }

        var id = latest.GetProperty("id").GetInt64();
        return await SendAsync(SimulatorClient, HttpMethod.Post, $"simulate/orders/{id}/cancel", null, $"Order {latest.GetProperty("name").GetString()} cancelled", cancellationToken);
    }

    public Task<DemoResult> AdjustShopifyStockAsync(string sku, int delta, CancellationToken cancellationToken) =>
        SendAsync(SimulatorClient, HttpMethod.Post, "simulate/stock", new { sku, delta }, $"Shopify admin changed {sku} by {delta}", cancellationToken);

    public Task<DemoResult> DuplicateWebhookAsync(CancellationToken cancellationToken) =>
        SendAsync(SimulatorClient, HttpMethod.Post, "simulate/duplicate", null, "Last webhook delivered again", cancellationToken);

    public Task<DemoResult> BadSignatureAsync(CancellationToken cancellationToken) =>
        SendAsync(SimulatorClient, HttpMethod.Post, "simulate/bad-signature", null, "Webhook with a forged signature sent", cancellationToken);

    public Task<DemoResult> OutOfOrderAsync(CancellationToken cancellationToken) =>
        SendAsync(SimulatorClient, HttpMethod.Post, "simulate/orders/out-of-order", null, "Cancel delivered before its create", cancellationToken);

    public Task<DemoResult> BurstAsync(int count, int seconds, CancellationToken cancellationToken) =>
        SendAsync(SimulatorClient, HttpMethod.Post, "simulate/burst", new { count, seconds }, $"Burst of {count} orders over {seconds}s started", cancellationToken);

    public Task<DemoResult> TouchProductsAsync(CancellationToken cancellationToken) =>
        SendAsync(SimulatorClient, HttpMethod.Post, "simulate/products/touch-all", null, "products/update sent for every product", cancellationToken);

    public Task<DemoResult> SetErpModeAsync(string mode, CancellationToken cancellationToken) =>
        SendAsync(ErpClient, HttpMethod.Post, "admin/fail-mode", new { mode }, $"ERP failure mode: {mode}", cancellationToken);

    public async Task<string> GetErpModeAsync(CancellationToken cancellationToken)
    {
        try
        {
            var http = httpClientFactory.CreateClient(ErpClient);
            var result = await http.GetFromJsonAsync<JsonElement>("admin/fail-mode", cancellationToken);
            return result.GetProperty("mode").GetString() ?? "Off";
        }
        catch (HttpRequestException)
        {
            return "Unknown";
        }
    }

    public Task<DemoResult> SetErpStockAsync(string sku, int available, CancellationToken cancellationToken) =>
        SendAsync(ErpClient, HttpMethod.Put, $"api/stock/{Uri.EscapeDataString(sku)}", new { available }, $"ERP stock for {sku} set to {available}", cancellationToken);

    private async Task<DemoResult> SendAsync(string client, HttpMethod method, string path, object? body, string success, CancellationToken cancellationToken)
    {
        try
        {
            var http = httpClientFactory.CreateClient(client);
            using var request = new HttpRequestMessage(method, path);
            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            using var response = await http.SendAsync(request, cancellationToken);
            return response.IsSuccessStatusCode
                ? new DemoResult(true, success)
                : new DemoResult(false, $"{path} returned {(int)response.StatusCode}");
        }
        catch (HttpRequestException ex)
        {
            return new DemoResult(false, ex.Message);
        }
    }
}
