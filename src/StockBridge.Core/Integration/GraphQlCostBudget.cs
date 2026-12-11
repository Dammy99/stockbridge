namespace StockBridge.Core.Integration;

public sealed record ThrottleStatus(double MaximumAvailable, double CurrentlyAvailable, double RestoreRate);

public sealed class GraphQlCostBudget
{
    private readonly Lock _gate = new();
    private ThrottleStatus? _status;
    private DateTimeOffset _observedAt;

    public double Estimate(DateTimeOffset now)
    {
        lock (_gate)
        {
            return EstimateUnsafe(now);
        }
    }

    public TimeSpan GetDelay(double requestedCost, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_status is null || _status.RestoreRate <= 0)
            {
                return TimeSpan.Zero;
            }

            var cost = Math.Min(requestedCost, _status.MaximumAvailable);
            var available = EstimateUnsafe(now);
            if (available >= cost)
            {
                _status = _status with { CurrentlyAvailable = available - cost };
                _observedAt = now;
                return TimeSpan.Zero;
            }

            var missing = cost - available;
            return TimeSpan.FromSeconds(Math.Ceiling(missing / _status.RestoreRate * 10) / 10);
        }
    }

    public void Observe(ThrottleStatus status, DateTimeOffset now)
    {
        lock (_gate)
        {
            _status = status;
            _observedAt = now;
        }
    }

    private double EstimateUnsafe(DateTimeOffset now)
    {
        if (_status is null)
        {
            return double.MaxValue;
        }

        var elapsed = Math.Max(0, (now - _observedAt).TotalSeconds);
        return Math.Min(_status.MaximumAvailable, _status.CurrentlyAvailable + (elapsed * _status.RestoreRate));
    }
}
