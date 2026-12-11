using StockBridge.Core.Domain;

namespace StockBridge.Core.Messaging;

public interface IInboxHandler
{
    string Topic { get; }

    Task HandleAsync(InboxMessage message, CancellationToken cancellationToken);
}

public interface IOutboxHandler
{
    string Type { get; }

    Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken);
}
