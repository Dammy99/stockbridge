using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MockErp.Api.Data;
using Npgsql;

namespace MockErp.Api.Services;

public sealed record OperationResult(int StatusCode, object Body);

public sealed class Idempotency(IDbContextFactory<ErpDbContext> factory, TimeProvider clock)
{
    public const string HeaderName = "Idempotency-Key";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IResult> ExecuteAsync(
        HttpContext context,
        object? requestBody,
        Func<CancellationToken, Task<OperationResult>> operation,
        CancellationToken cancellationToken)
    {
        if (!context.Request.Headers.TryGetValue(HeaderName, out var values) || string.IsNullOrWhiteSpace(values))
        {
            return Results.Problem($"The {HeaderName} header is required.", statusCode: StatusCodes.Status400BadRequest);
        }

        var key = values.ToString();
        var hash = Hash($"{context.Request.Method} {context.Request.Path}", requestBody);

        var existing = await BeginAsync(key, hash, cancellationToken);
        if (existing is not null)
        {
            return Replay(existing, hash);
        }

        OperationResult result;
        try
        {
            result = await operation(cancellationToken);
        }
        catch
        {
            await ForgetAsync(key, cancellationToken);
            throw;
        }

        var body = JsonSerializer.Serialize(result.Body, Json);
        if (result.StatusCode >= 500)
        {
            await ForgetAsync(key, cancellationToken);
        }
        else
        {
            await CompleteAsync(key, result.StatusCode, body, cancellationToken);
        }

        return Results.Text(body, "application/json", Encoding.UTF8, result.StatusCode);
    }

    private async Task<IdempotencyRecord?> BeginAsync(string key, string hash, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        db.IdempotencyRecords.Add(new IdempotencyRecord { Key = key, RequestHash = hash, CreatedAt = clock.GetUtcNow() });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            return await db.IdempotencyRecords.AsNoTracking().FirstAsync(r => r.Key == key, cancellationToken);
        }
    }

    private async Task CompleteAsync(string key, int statusCode, string body, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.IdempotencyRecords
            .Where(r => r.Key == key)
            .ExecuteUpdateAsync(
                s => s.SetProperty(r => r.StatusCode, statusCode)
                    .SetProperty(r => r.ResponseBody, body)
                    .SetProperty(r => r.CompletedAt, clock.GetUtcNow()),
                cancellationToken);
    }

    private async Task ForgetAsync(string key, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(CancellationToken.None);
        await db.IdempotencyRecords.Where(r => r.Key == key).ExecuteDeleteAsync(CancellationToken.None);
    }

    private static IResult Replay(IdempotencyRecord record, string hash)
    {
        if (record.RequestHash != hash)
        {
            return Results.Problem(
                "The idempotency key was already used with a different request.",
                statusCode: StatusCodes.Status422UnprocessableEntity);
        }

        if (record.CompletedAt is null || record.StatusCode is null)
        {
            return Results.Problem(
                "A request with this idempotency key is still in progress.",
                statusCode: StatusCodes.Status409Conflict);
        }

        return Results.Text(record.ResponseBody ?? "{}", "application/json", Encoding.UTF8, record.StatusCode.Value);
    }

    private static string Hash(string route, object? body)
    {
        var payload = route + JsonSerializer.Serialize(body, Json);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }
}
