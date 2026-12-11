using Microsoft.EntityFrameworkCore;
using MockErp.Api.Data;

namespace MockErp.Api.Services;

public sealed class StockLedger(ErpDbContext db, TimeProvider clock)
{
    public async Task<long> SetAsync(string sku, int available, CancellationToken cancellationToken)
    {
        var item = await GetOrCreateAsync(sku, cancellationToken);
        return await ApplyAsync(item, available, cancellationToken);
    }

    public async Task<long> AdjustAsync(string sku, int delta, CancellationToken cancellationToken)
    {
        var item = await GetOrCreateAsync(sku, cancellationToken);
        return await ApplyAsync(item, item.Available + delta, cancellationToken);
    }

    private async Task<long> ApplyAsync(StockItem item, int available, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var sequence = await db.NextSequenceAsync(cancellationToken);
        item.Available = available;
        item.Sequence = sequence;
        item.UpdatedAt = now;

        db.StockEvents.Add(new StockEvent
        {
            EventId = Guid.CreateVersion7(),
            Sku = item.Sku,
            Available = available,
            Sequence = sequence,
            OccurredAt = now,
            NextAttemptAt = now
        });

        return sequence;
    }

    private async Task<StockItem> GetOrCreateAsync(string sku, CancellationToken cancellationToken)
    {
        var item = db.Stock.Local.FirstOrDefault(s => s.Sku == sku)
            ?? await db.Stock.FirstOrDefaultAsync(s => s.Sku == sku, cancellationToken);

        if (item is null)
        {
            item = new StockItem { Sku = sku, UpdatedAt = clock.GetUtcNow() };
            db.Stock.Add(item);
        }

        return item;
    }
}
