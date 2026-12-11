using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Catalog;
using StockBridge.Core.Domain;
using StockBridge.Core.Stock;

namespace StockBridge.Core.Jobs;

public interface IJob
{
    JobKind Kind { get; }

    Task<string> RunAsync(JobRun run, CancellationToken cancellationToken);
}

public sealed record ExportResult(int Variants, IReadOnlyDictionary<string, int> ShopifyAvailableBySku);

public sealed class CatalogExport(
    IStockBridgeDb db,
    IShopifyClient shopify,
    MappingService mappings,
    StockService stock,
    TimeProvider clock)
{
    private const int BatchSize = 500;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(30);

    public async Task<ExportResult> RunAsync(JobRun run, CancellationToken cancellationToken)
    {
        var operationId = await shopify.StartVariantExportAsync(cancellationToken);
        run.TrackBulkOperation(operationId);
        await db.SaveChangesAsync(cancellationToken);

        var operation = await WaitForCompletionAsync(operationId, cancellationToken);
        var available = new Dictionary<string, int>(StringComparer.Ordinal);
        if (operation.Url is null)
        {
            return new ExportResult(0, available);
        }

        var batch = new List<ShopifyVariantSnapshot>(BatchSize);
        var total = 0;
        await foreach (var variant in shopify.ReadVariantExportAsync(operation.Url, cancellationToken))
        {
            batch.Add(variant);
            if (batch.Count == BatchSize)
            {
                total += await ApplyBatchAsync(batch, available, cancellationToken);
                run.ReportProgress(total);
                await db.SaveChangesAsync(cancellationToken);
                db.ClearTracking();
                db.JobRuns.Attach(run);
                batch.Clear();
            }
        }

        total += await ApplyBatchAsync(batch, available, cancellationToken);
        run.ReportProgress(total);
        await db.SaveChangesAsync(cancellationToken);

        return new ExportResult(total, available);
    }

    private async Task<int> ApplyBatchAsync(
        List<ShopifyVariantSnapshot> batch,
        Dictionary<string, int> available,
        CancellationToken cancellationToken)
    {
        if (batch.Count == 0)
        {
            return 0;
        }

        var updated = await mappings.UpsertAsync(
            [.. batch.Select(v => new VariantData(v.VariantId, v.ProductId, v.InventoryItemId, v.Sku, v.ProductTitle, v.VariantTitle, v.UpdatedAt))],
            cancellationToken);

        var now = clock.GetUtcNow();
        var quantities = batch.ToDictionary(v => v.VariantId, v => v.Available);
        var skus = updated.Where(m => m.Sku is not null).Select(m => m.Sku!).Distinct().ToList();
        await db.StockStates.Where(s => skus.Contains(s.Sku)).LoadAsync(cancellationToken);
        foreach (var mapping in updated.Where(m => m.IsSyncable && m.Sku is not null))
        {
            if (quantities.GetValueOrDefault(mapping.ShopifyVariantId) is not { } quantity)
            {
                continue;
            }

            var state = await stock.GetOrCreateStateAsync(mapping.Sku!, cancellationToken);
            state.ApplyShopifyObservation(quantity, now);
            available[mapping.Sku!] = quantity;
        }

        return batch.Count;
    }

    private async Task<BulkOperationInfo> WaitForCompletionAsync(string operationId, CancellationToken cancellationToken)
    {
        var deadline = clock.GetUtcNow() + Timeout;
        while (true)
        {
            var operation = await shopify.GetBulkOperationAsync(operationId, cancellationToken);
            if (operation.IsCompleted)
            {
                return operation;
            }

            if (operation.IsFailed)
            {
                throw new PermanentException($"Bulk operation {operationId} ended with {operation.Status} ({operation.ErrorCode}).");
            }

            if (clock.GetUtcNow() > deadline)
            {
                throw new TransientException($"Bulk operation {operationId} did not finish within {Timeout}.");
            }

            await Task.Delay(PollInterval, clock, cancellationToken);
        }
    }
}
