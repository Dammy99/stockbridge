using Microsoft.Extensions.Logging;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;
using StockBridge.Core.Stock;

namespace StockBridge.Core.Handlers;

public sealed partial class ErpStockChangedHandler(
    StockService stock,
    SyncQueue queue,
    ILogger<ErpStockChangedHandler> logger) : IInboxHandler
{
    public string Topic => Topics.ErpStockChanged;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var payload = JsonDefaults.Deserialize<ErpStockChangedPayload>(message.Payload, JsonDefaults.Web);

        var state = await stock.GetOrCreateStateAsync(payload.Sku, cancellationToken);
        if (!state.ApplyErpSnapshot(payload.Available, payload.Sequence, payload.OccurredAt))
        {
            LogStale(payload.Sku, payload.Sequence, state.ErpSequence);
            return;
        }

        await stock.ReleaseReflectedReservationsAsync(state, cancellationToken);
        await queue.PushStockAsync(payload.Sku, message.CorrelationId, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "ERP snapshot {Sequence} for {Sku} is older than {Known}; skipped")]
    private partial void LogStale(string sku, long sequence, long known);
}
