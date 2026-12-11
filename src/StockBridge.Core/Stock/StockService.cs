using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;

namespace StockBridge.Core.Stock;

public sealed record StockView(StockState State, int Target, int HeldQuantity);

public sealed class StockService(IStockBridgeDb db)
{
    public async Task<StockState> GetOrCreateStateAsync(string sku, CancellationToken cancellationToken)
    {
        var state = db.StockStates.Local.FirstOrDefault(s => s.Sku == sku)
            ?? await db.StockStates.FirstOrDefaultAsync(s => s.Sku == sku, cancellationToken);

        if (state is null)
        {
            state = StockState.Create(sku);
            db.StockStates.Add(state);
        }

        return state;
    }

    public async Task<StockView?> GetViewAsync(string sku, CancellationToken cancellationToken)
    {
        var state = db.StockStates.Local.FirstOrDefault(s => s.Sku == sku)
            ?? await db.StockStates.FirstOrDefaultAsync(s => s.Sku == sku, cancellationToken);

        if (state?.ErpAvailable is not { } erpAvailable)
        {
            return null;
        }

        var reservations = await LoadReservationsAsync(sku, cancellationToken);
        var target = StockTarget.Calculate(erpAvailable, state.ErpSequence, reservations);
        return new StockView(state, target, erpAvailable - target);
    }

    public async Task ReleaseReflectedReservationsAsync(StockState state, CancellationToken cancellationToken)
    {
        var reservations = await LoadReservationsAsync(state.Sku, cancellationToken);
        foreach (var reservation in reservations.Where(r => r.IsReflectedIn(state.ErpSequence)))
        {
            db.Reservations.Remove(reservation);
        }
    }

    private async Task<List<Reservation>> LoadReservationsAsync(string sku, CancellationToken cancellationToken)
    {
        var stored = await db.Reservations.Where(r => r.Sku == sku).ToListAsync(cancellationToken);
        var added = db.Reservations.Local.Where(r => r.Sku == sku && !stored.Contains(r));
        return [.. stored.Concat(added).Distinct()];
    }
}
