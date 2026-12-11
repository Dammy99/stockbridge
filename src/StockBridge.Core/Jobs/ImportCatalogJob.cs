using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;

namespace StockBridge.Core.Jobs;

public sealed class ImportCatalogJob(IStockBridgeDb db, CatalogExport export) : IJob
{
    public JobKind Kind => JobKind.Import;

    public async Task<string> RunAsync(JobRun run, CancellationToken cancellationToken)
    {
        var result = await export.RunAsync(run, cancellationToken);
        var flagged = await db.ProductMappings.CountAsync(m => !m.IsSyncable, cancellationToken);
        return $"Imported {result.Variants} variants; {flagged} flagged (missing or duplicate SKU).";
    }
}
