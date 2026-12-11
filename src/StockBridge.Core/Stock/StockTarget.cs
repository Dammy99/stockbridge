using StockBridge.Core.Domain;

namespace StockBridge.Core.Stock;

public static class StockTarget
{
    public static int Calculate(int erpAvailable, long erpSequence, IEnumerable<Reservation> reservations)
    {
        var held = reservations
            .Where(r => !r.IsCancelled && !r.IsReflectedIn(erpSequence))
            .Sum(r => r.Quantity);

        return Math.Max(0, erpAvailable - held);
    }
}
