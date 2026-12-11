using Npgsql;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Api.Dashboard;

public sealed partial class LiveUpdates(IConfiguration configuration, TimeProvider clock, ILogger<LiveUpdates> logger) : BackgroundService
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Reconnect = TimeSpan.FromSeconds(3);
    private int _scheduled;

    public event Action? Changed;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var connectionString = configuration.GetConnectionString(PersistenceSetup.ConnectionName);
        if (string.IsNullOrEmpty(connectionString))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync(stoppingToken);
                connection.Notification += (_, _) => Raise();

                await using (var command = new NpgsqlCommand($"LISTEN {PersistenceSetup.ChangesChannel}", connection))
                {
                    await command.ExecuteNonQueryAsync(stoppingToken);
                }

                while (!stoppingToken.IsCancellationRequested)
                {
                    await connection.WaitAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LogListenFailed(ex);
                await Task.Delay(Reconnect, clock, stoppingToken);
            }
        }
    }

    private void Raise()
    {
        if (Interlocked.CompareExchange(ref _scheduled, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Delay(Debounce, clock).ContinueWith(
            _ =>
            {
                Interlocked.Exchange(ref _scheduled, 0);
                Changed?.Invoke();
            },
            TaskScheduler.Default);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Live update listener lost its connection; reconnecting")]
    private partial void LogListenFailed(Exception exception);
}
