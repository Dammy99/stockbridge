using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using StockBridge.Core;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Integration;

namespace StockBridge.Infrastructure.Erp;

public sealed class ErpOptions
{
    public const string SectionName = "Erp";

    [Required]
    public Uri BaseUrl { get; set; } = new("http://localhost:5100");

    [Required]
    public string WebhookSecret { get; set; } = string.Empty;

    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(5);
}

public sealed class ErpClient(HttpClient http) : IErpClient
{
    private const int PageSize = 500;

    public Task<ErpOrderResult> CreateOrderAsync(ErpOrderRequest request, string idempotencyKey, CancellationToken cancellationToken) =>
        SendAsync<ErpOrderResult>(HttpMethod.Post, "api/orders", request, idempotencyKey, cancellationToken);

    public Task<ErpOrderResult> CancelOrderAsync(string erpOrderId, string idempotencyKey, CancellationToken cancellationToken) =>
        SendAsync<ErpOrderResult>(
            HttpMethod.Post,
            $"api/orders/{Uri.EscapeDataString(erpOrderId)}/cancel",
            null,
            idempotencyKey,
            cancellationToken);

    public async IAsyncEnumerable<ErpStockItem> GetAllStockAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var page = 1;
        while (true)
        {
            var path = string.Create(CultureInfo.InvariantCulture, $"api/stock?page={page}&pageSize={PageSize}");
            var result = await SendAsync<StockPage>(HttpMethod.Get, path, null, null, cancellationToken);
            foreach (var item in result.Items)
            {
                yield return item;
            }

            if (!result.HasMore)
            {
                yield break;
            }

            page++;
        }
    }

    private async Task<T> SendAsync<T>(
        HttpMethod method,
        string path,
        object? body,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonDefaults.Web);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new IntegrationException($"ERP {method} {path}: {ex.Message}", isTransient: true, innerException: ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new IntegrationException($"ERP {method} {path}: request timed out.", isTransient: true, innerException: ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var status = (int)response.StatusCode;
                var detail = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new IntegrationException(
                    $"ERP {method} {path} returned {status}. {(detail.Length > 300 ? detail[..300] : detail)}",
                    IntegrationException.IsTransientStatus(status),
                    status,
                    response.Headers.RetryAfter?.Delta);
            }

            return await response.Content.ReadFromJsonAsync<T>(JsonDefaults.Web, cancellationToken)
                ?? throw new IntegrationException($"ERP {method} {path} returned an empty body.", isTransient: true);
        }
    }

    private sealed record StockPage(IReadOnlyList<ErpStockItem> Items, bool HasMore);
}
