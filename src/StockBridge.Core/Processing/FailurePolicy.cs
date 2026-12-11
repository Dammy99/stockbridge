using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StockBridge.Core.Domain;

namespace StockBridge.Core.Processing;

public enum FailureKind
{
    Transient,
    Permanent,
    Park
}

public sealed record FailureDecision(FailureKind Kind, TimeSpan? RetryAfter = null);

public static class ErrorClassifier
{
    public static FailureDecision Classify(Exception exception, CancellationToken cancellationToken = default) =>
        exception switch
        {
            ParkException => new(FailureKind.Park),
            PermanentException => new(FailureKind.Permanent),
            TransientException transient => new(FailureKind.Transient, transient.RetryAfter),
            IntegrationException integration => new(
                integration.IsTransient ? FailureKind.Transient : FailureKind.Permanent,
                integration.RetryAfter),
            HttpRequestException http when http.StatusCode is { } status =>
                new(IntegrationException.IsTransientStatus((int)status) ? FailureKind.Transient : FailureKind.Permanent),
            HttpRequestException => new(FailureKind.Transient),
            TimeoutException => new(FailureKind.Transient),
            OperationCanceledException when !cancellationToken.IsCancellationRequested => new(FailureKind.Transient),
            DbUpdateException => new(FailureKind.Transient),
            System.Text.Json.JsonException => new(FailureKind.Permanent),
            FormatException => new(FailureKind.Permanent),
            _ => new(FailureKind.Transient)
        };
}

public sealed class RetryPolicy(IOptions<SyncOptions> options)
{
    private readonly SyncOptions _options = options.Value;

    public TimeSpan GetDelay(int attempt, double jitter)
    {
        var exponent = Math.Clamp(attempt - 1, 0, 20);
        var raw = _options.BaseRetryDelay.TotalMilliseconds * Math.Pow(2, exponent);
        var capped = Math.Min(raw, _options.MaxRetryDelay.TotalMilliseconds);
        var withJitter = capped * (0.5 + (Math.Clamp(jitter, 0, 1) / 2));
        return TimeSpan.FromMilliseconds(withJitter);
    }

    public void Apply(QueuedMessage message, Exception exception, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var decision = ErrorClassifier.Classify(exception, cancellationToken);
        var error = $"{exception.GetType().Name}: {exception.Message}";

        switch (decision.Kind)
        {
            case FailureKind.Park when now - message.CreatedAt < _options.ParkTimeout:
                message.Park(now, _options.ParkDelay, error);
                break;
            case FailureKind.Park:
                message.DeadLetter(now, $"Parked longer than {_options.ParkTimeout}. {error}");
                break;
            case FailureKind.Transient when message.Attempts < _options.MaxAttempts:
                message.ScheduleRetry(now, decision.RetryAfter ?? GetDelay(message.Attempts, Random.Shared.NextDouble()), error);
                break;
            case FailureKind.Transient:
                message.DeadLetter(now, $"Gave up after {message.Attempts} attempts. {error}");
                break;
            default:
                message.DeadLetter(now, error);
                break;
        }
    }
}
