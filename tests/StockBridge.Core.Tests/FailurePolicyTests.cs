using System.Net;
using Microsoft.Extensions.Options;
using StockBridge.Core.Domain;
using StockBridge.Core.Processing;

namespace StockBridge.Core.Tests;

[Trait("Category", "Unit")]
public sealed class FailurePolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    private readonly SyncOptions _options = new()
    {
        MaxAttempts = 3,
        BaseRetryDelay = TimeSpan.FromSeconds(2),
        MaxRetryDelay = TimeSpan.FromSeconds(60),
        ParkDelay = TimeSpan.FromSeconds(10),
        ParkTimeout = TimeSpan.FromMinutes(10)
    };

    [Theory]
    [InlineData(408)]
    [InlineData(409)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public void Retryable_status_codes_are_transient(int status) =>
        ErrorClassifier.Classify(new IntegrationException("x", IntegrationException.IsTransientStatus(status), status), TestContext.Current.CancellationToken)
            .Kind.ShouldBe(FailureKind.Transient);

    [Theory]
    [InlineData(400)]
    [InlineData(404)]
    [InlineData(422)]
    public void Client_errors_are_permanent(int status) =>
        ErrorClassifier.Classify(new HttpRequestException("x", null, (HttpStatusCode)status), TestContext.Current.CancellationToken)
            .Kind.ShouldBe(FailureKind.Permanent);

    [Fact]
    public void Network_failures_and_timeouts_are_transient()
    {
        ErrorClassifier.Classify(new HttpRequestException("connection refused"), TestContext.Current.CancellationToken).Kind.ShouldBe(FailureKind.Transient);
        ErrorClassifier.Classify(new TaskCanceledException(), TestContext.Current.CancellationToken).Kind.ShouldBe(FailureKind.Transient);
    }

    [Fact]
    public void Malformed_payload_is_permanent() =>
        ErrorClassifier.Classify(new System.Text.Json.JsonException(), TestContext.Current.CancellationToken).Kind.ShouldBe(FailureKind.Permanent);

    [Fact]
    public void Transient_failure_is_retried_with_backoff()
    {
        var message = Claimed(attempts: 1);

        Policy().Apply(message, new TransientException("ERP busy"), Now, CancellationToken.None);

        message.Status.ShouldBe(MessageStatus.Pending);
        message.NextAttemptAt.ShouldBeInRange(Now.AddSeconds(1), Now.AddSeconds(2));
        message.LastError.ShouldNotBeNull().ShouldContain("ERP busy");
    }

    [Fact]
    public void Explicit_retry_after_wins_over_backoff()
    {
        var message = Claimed(attempts: 1);

        Policy().Apply(message, new TransientException("throttled", TimeSpan.FromSeconds(7)), Now, CancellationToken.None);

        message.NextAttemptAt.ShouldBe(Now.AddSeconds(7));
    }

    [Fact]
    public void Transient_failure_is_dead_lettered_after_max_attempts()
    {
        var message = Claimed(attempts: 3);

        Policy().Apply(message, new TransientException("still down"), Now, CancellationToken.None);

        message.Status.ShouldBe(MessageStatus.DeadLettered);
        message.LastError.ShouldNotBeNull().ShouldStartWith("Gave up after 3 attempts");
    }

    [Fact]
    public void Permanent_failure_is_dead_lettered_at_once()
    {
        var message = Claimed(attempts: 1);

        Policy().Apply(message, new PermanentException("unknown SKU"), Now, CancellationToken.None);

        message.Status.ShouldBe(MessageStatus.DeadLettered);
    }

    [Fact]
    public void Early_event_is_parked_until_the_park_timeout()
    {
        var fresh = Claimed(attempts: 5, createdAt: Now.AddMinutes(-1));
        Policy().Apply(fresh, new ParkException("create not seen yet"), Now, CancellationToken.None);
        fresh.Status.ShouldBe(MessageStatus.Parked);
        fresh.NextAttemptAt.ShouldBe(Now.AddSeconds(10));

        var old = Claimed(attempts: 5, createdAt: Now.AddMinutes(-11));
        Policy().Apply(old, new ParkException("create not seen yet"), Now, CancellationToken.None);
        old.Status.ShouldBe(MessageStatus.DeadLettered);
    }

    [Theory]
    [InlineData(1, 0.0, 1)]
    [InlineData(1, 1.0, 2)]
    [InlineData(3, 1.0, 8)]
    [InlineData(20, 1.0, 60)]
    public void Backoff_doubles_with_jitter_and_is_capped(int attempt, double jitter, double expectedSeconds) =>
        Policy().GetDelay(attempt, jitter).TotalSeconds.ShouldBe(expectedSeconds, 0.001);

    private RetryPolicy Policy() => new(Options.Create(_options));

    private static InboxMessage Claimed(int attempts, DateTimeOffset? createdAt = null)
    {
        var message = InboxMessage.Receive(MessageSource.Shopify, "orders/create", Guid.NewGuid().ToString(), "order:1", "{}", createdAt ?? Now);
        typeof(QueuedMessage).GetProperty(nameof(QueuedMessage.Attempts))!.SetValue(message, attempts);
        return message;
    }
}
