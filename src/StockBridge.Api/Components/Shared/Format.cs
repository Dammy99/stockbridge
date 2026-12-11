using System.Globalization;
using System.Text.Json;
using StockBridge.Api.Dashboard;
using StockBridge.Core.Domain;

namespace StockBridge.Api.Components.Shared;

public static class Format
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Ago(DateTimeOffset? value)
    {
        if (value is not { } at)
        {
            return "—";
        }

        var elapsed = DateTimeOffset.UtcNow - at;
        return elapsed.TotalSeconds switch
        {
            < 0 => "in " + Span(-elapsed),
            < 5 => "just now",
            _ => Span(elapsed) + " ago"
        };
    }

    public static string Span(TimeSpan span) => span.TotalSeconds switch
    {
        < 60 => $"{span.TotalSeconds:0}s",
        < 3600 => $"{span.TotalMinutes:0}m",
        < 86400 => $"{span.TotalHours:0}h",
        _ => $"{span.TotalDays:0}d"
    };

    public static string Seconds(double? value) => value is { } v ? v < 1 ? $"{v * 1000:0} ms" : $"{v:0.0} s" : "—";

    public static string Number(int? value) => value?.ToString("N0", CultureInfo.InvariantCulture) ?? "—";

    public static string Money(decimal value, string currency) =>
        string.Create(CultureInfo.InvariantCulture, $"{value:N2} {currency}");

    public static string Percent(decimal value) => value.ToString("P1", CultureInfo.InvariantCulture);

    public static string Timestamp(DateTimeOffset? value) =>
        value?.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture) ?? "—";

    public static string Json(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return "(payload purged after the retention period)";
        }

        try
        {
            using var document = JsonDocument.Parse(payload);
            return JsonSerializer.Serialize(document.RootElement, Indented);
        }
        catch (JsonException)
        {
            return payload;
        }
    }

    public static string StatusClass(MessageStatus status) => status switch
    {
        MessageStatus.Done => "badge ok",
        MessageStatus.DeadLettered => "badge bad",
        MessageStatus.Parked => "badge warn",
        MessageStatus.Processing => "badge info",
        _ => "badge neutral"
    };

    public static string StatusClass(JobStatus status) => status switch
    {
        JobStatus.Succeeded => "badge ok",
        JobStatus.Failed => "badge bad",
        JobStatus.Running => "badge info",
        _ => "badge neutral"
    };

    public static (string Css, string Label) StockState(StockSyncState state) => state switch
    {
        StockSyncState.InSync => ("badge ok", "In sync"),
        StockSyncState.Syncing => ("badge info", "Syncing"),
        StockSyncState.Drift => ("badge warn", "Drift"),
        StockSyncState.AwaitingErp => ("badge neutral", "Awaiting ERP"),
        _ => ("badge bad", "Not syncable")
    };

    public static string Label(MessageStatus status) => status == MessageStatus.DeadLettered ? "Dead letter" : status.ToString();
}
