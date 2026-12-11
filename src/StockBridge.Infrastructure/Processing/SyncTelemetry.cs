using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace StockBridge.Infrastructure.Processing;

public sealed class SyncTelemetry : IDisposable
{
    public const string Name = "StockBridge";

    private readonly Meter _meter;
    private readonly Counter<long> _processed;
    private readonly Histogram<double> _lag;

    public SyncTelemetry(IMeterFactory meterFactory)
    {
        _meter = meterFactory.Create(Name);
        _processed = _meter.CreateCounter<long>("stockbridge.messages.processed", description: "Messages processed by outcome");
        _lag = _meter.CreateHistogram<double>("stockbridge.sync.lag", unit: "s", description: "Time from receipt to completion");
    }

    public static ActivitySource ActivitySource { get; } = new(Name);

    public void Record(string queue, string topic, string outcome, TimeSpan? lag)
    {
        _processed.Add(1, new("queue", queue), new("topic", topic), new("outcome", outcome));
        if (lag is { } value)
        {
            _lag.Record(value.TotalSeconds, new KeyValuePair<string, object?>("queue", queue), new("topic", topic));
        }
    }

    public void Dispose() => _meter.Dispose();
}
