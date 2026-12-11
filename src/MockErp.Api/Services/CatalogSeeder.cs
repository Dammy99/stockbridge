using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MockErp.Api.Data;

namespace MockErp.Api.Services;

public sealed partial class CatalogSeeder(
    IDbContextFactory<ErpDbContext> factory,
    IServiceScopeFactory scopes,
    IHostEnvironment environment,
    ILogger<CatalogSeeder> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await db.Database.EnsureCreatedAsync(cancellationToken);
        if (!await db.Stock.AnyAsync(cancellationToken))
        {
            await SeedAsync(cancellationToken);
        }
    }

    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        await using (var db = await factory.CreateDbContextAsync(cancellationToken))
        {
            await db.StockEvents.ExecuteDeleteAsync(cancellationToken);
            await db.IdempotencyRecords.ExecuteDeleteAsync(cancellationToken);
            await db.Orders.ExecuteDeleteAsync(cancellationToken);
            await db.Stock.ExecuteDeleteAsync(cancellationToken);
        }

        await SeedAsync(cancellationToken);
    }

    private async Task SeedAsync(CancellationToken cancellationToken)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "catalog.json");
        if (!File.Exists(path))
        {
            path = Path.Combine(environment.ContentRootPath, "..", "..", "demo", "catalog.json");
        }

        await using var stream = File.OpenRead(path);
        var catalog = await JsonSerializer.DeserializeAsync<Catalog>(stream, Json, cancellationToken)
            ?? throw new InvalidOperationException("Demo catalog is empty.");

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ErpDbContext>();
        var ledger = scope.ServiceProvider.GetRequiredService<StockLedger>();

        var seeded = new HashSet<string>(StringComparer.Ordinal);
        foreach (var variant in catalog.Products.SelectMany(p => p.Variants))
        {
            if (variant.Sku is { } sku && seeded.Add(sku))
            {
                await ledger.SetAsync(sku, variant.Stock, cancellationToken);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        LogSeeded(seeded.Count);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Seeded ERP stock for {Count} SKUs")]
    private partial void LogSeeded(int count);

    private sealed record Catalog(IReadOnlyList<CatalogProduct> Products);

    private sealed record CatalogProduct(IReadOnlyList<CatalogVariant> Variants);

    private sealed record CatalogVariant(string? Sku, int Stock);
}
