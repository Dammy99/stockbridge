namespace StockBridge.Simulator.Shop;

public sealed partial class BurstRunner(
    ShopOperations shop,
    IHostApplicationLifetime lifetime,
    TimeProvider clock,
    ILogger<BurstRunner> logger)
{
    private int _running;

    public bool TryStart(int count, TimeSpan duration)
    {
        if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
        {
            return false;
        }

        _ = Task.Run(() => RunAsync(Math.Clamp(count, 1, 5000), duration, lifetime.ApplicationStopping));
        return true;
    }

    private async Task RunAsync(int count, TimeSpan duration, CancellationToken cancellationToken)
    {
        try
        {
            var interval = duration / count;
            var placed = 0;
            for (var i = 0; i < count && !cancellationToken.IsCancellationRequested; i++)
            {
                if (shop.PlaceOrder(null) is not null)
                {
                    placed++;
                }

                await Task.Delay(interval, clock, cancellationToken);
            }

            LogFinished(placed, count);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Interlocked.Exchange(ref _running, 0);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Burst finished: {Placed} of {Requested} orders placed")]
    private partial void LogFinished(int placed, int requested);
}
