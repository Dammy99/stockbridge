namespace StockBridge.Core;

public class IntegrationException(string message, bool isTransient, int? statusCode = null, TimeSpan? retryAfter = null, Exception? innerException = null)
    : Exception(message, innerException)
{
    public bool IsTransient { get; } = isTransient;
    public int? StatusCode { get; } = statusCode;
    public TimeSpan? RetryAfter { get; } = retryAfter;

    public static bool IsTransientStatus(int statusCode) =>
        statusCode is 408 or 409 or 425 or 429 || statusCode >= 500;
}

public sealed class TransientException(string message, TimeSpan? retryAfter = null) : Exception(message)
{
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed class PermanentException(string message) : Exception(message);

public sealed class ParkException(string reason) : Exception(reason);
