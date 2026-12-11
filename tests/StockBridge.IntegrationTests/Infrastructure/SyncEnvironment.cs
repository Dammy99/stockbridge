using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MockErp.Api.Data;
using MockErp.Api.Services;
using Npgsql;
using StockBridge.Api.Webhooks;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Infrastructure;
using StockBridge.Infrastructure.Erp;
using StockBridge.Infrastructure.Persistence;
using StockBridge.Infrastructure.Processing;
using StockBridge.Infrastructure.Shopify;
using StockBridge.Simulator.Shop;
using Testcontainers.PostgreSql;

namespace StockBridge.IntegrationTests.Infrastructure;

public sealed class SyncEnvironment : IAsyncLifetime
{
    public const string ShopifySecret = "test-shopify-secret";
    public const string ErpSecret = "test-erp-secret";
    public const string ClientId = "test-client-id";
    public const string ApiKey = "test-api-key";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public WebApplicationFactory<InboxWriter> Api { get; private set; } = null!;
    public WebApplicationFactory<StockLedger> Erp { get; private set; } = null!;
    public WebApplicationFactory<ShopState> Shopify { get; private set; } = null!;
    public WorkerHost Worker { get; private set; } = null!;

    public HttpClient ApiClient { get; private set; } = null!;
    public HttpClient ErpClient { get; private set; } = null!;
    public HttpClient ShopifyClient { get; private set; } = null!;

    public string StockBridgeConnectionString { get; private set; } = string.Empty;
    public string ErpConnectionString { get; private set; } = string.Empty;

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        var builder = new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString());
        builder.Database = "stockbridge";
        StockBridgeConnectionString = builder.ConnectionString;
        builder.Database = "erp";
        ErpConnectionString = builder.ConnectionString;

        Api = new WebApplicationFactory<InboxWriter>().WithWebHostBuilder(web => web
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:stockbridge", StockBridgeConnectionString)
            .UseSetting("Shopify:ClientSecret", ShopifySecret)
            .UseSetting("Erp:WebhookSecret", ErpSecret)
            .UseSetting("Dashboard:ApiKey", ApiKey));
        ApiClient = Api.CreateClient();

        Erp = new WebApplicationFactory<StockLedger>().WithWebHostBuilder(web => web
            .UseEnvironment("Testing")
            .UseSetting("ConnectionStrings:erp", ErpConnectionString)
            .UseSetting("Erp:WebhookUrl", "http://localhost/webhooks/erp")
            .UseSetting("Erp:WebhookSecret", ErpSecret)
            .UseSetting("Erp:TimeoutModeDelay", "00:00:02")
            .UseSetting("Erp:SlowModeDelay", "00:00:00.300")
            .ConfigureServices(services => services
                .AddHttpClient(StockEventPublisher.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => Api.Server.CreateHandler())));
        ErpClient = Erp.CreateClient();

        Shopify = new WebApplicationFactory<ShopState>().WithWebHostBuilder(web => web
            .UseEnvironment("Testing")
            .UseSetting("Simulator:WebhookUrl", "http://localhost/webhooks/shopify")
            .UseSetting("Simulator:ClientId", ClientId)
            .UseSetting("Simulator:ClientSecret", ShopifySecret)
            .UseSetting("Simulator:BulkOperationDuration", "00:00:00.200")
            .ConfigureServices(services => services
                .AddHttpClient(WebhookSender.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => Api.Server.CreateHandler())));
        ShopifyClient = Shopify.CreateClient();

        Worker = CreateWorker();
    }

    public WorkerHost CreateWorker(Uri? shopifyBaseUrl = null, Action<IDictionary<string, string?>>? configure = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Warning",
            ["ConnectionStrings:stockbridge"] = StockBridgeConnectionString,
            ["Shopify:AdminBaseUrl"] = (shopifyBaseUrl ?? new Uri("http://localhost")).ToString(),
            ["Shopify:ClientId"] = ClientId,
            ["Shopify:ClientSecret"] = ShopifySecret,
            ["Shopify:RequestTimeout"] = "00:00:05",
            ["Erp:BaseUrl"] = "http://localhost",
            ["Erp:WebhookSecret"] = ErpSecret,
            ["Erp:RequestTimeout"] = "00:00:01",
            ["Sync:BaseRetryDelay"] = "00:00:00.100",
            ["Sync:MaxRetryDelay"] = "00:00:01",
            ["Sync:MaxAttempts"] = "12",
            ["Sync:ParkDelay"] = "00:00:00.200",
            ["Sync:DriftGracePeriod"] = "00:00:00.500",
            ["Sync:StockMismatchDelay"] = "00:00:00.200",
            ["Sync:IdlePollInterval"] = "00:00:00.050"
        };
        configure?.Invoke(settings);

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.AddStockBridgePersistence();
        builder.AddStockBridgeIntegrations();
        builder.AddStockBridgeProcessing();

        if (shopifyBaseUrl is null)
        {
            foreach (var name in new[] { ShopifyHttpClients.Admin, ShopifyHttpClients.Files, ShopifyHttpClients.Auth })
            {
                builder.Services.AddHttpClient(name).ConfigurePrimaryHttpMessageHandler(() => Shopify.Server.CreateHandler());
            }
        }

        builder.Services.AddHttpClient<IErpClient, ErpClient>().ConfigurePrimaryHttpMessageHandler(() => Erp.Server.CreateHandler());

        return new WorkerHost(builder.Build(), this);
    }

    public async Task ResetAsync(CancellationToken cancellationToken)
    {
        await SetErpModeAsync("Off", cancellationToken);
        (await ShopifyClient.PostAsync("/simulate/reset", null, cancellationToken)).EnsureSuccessStatusCode();

        await using (var db = CreateDb())
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                TRUNCATE inbox_messages, outbox_messages, product_mappings, stock_states, reservations,
                         order_lines, orders, stock_drifts, job_runs RESTART IDENTITY
                """,
                cancellationToken);
        }

        (await ErpClient.PostAsync("/admin/reset", null, cancellationToken)).EnsureSuccessStatusCode();
        await Worker.ImportCatalogAsync(cancellationToken);
    }

    public Task SetErpModeAsync(string mode, CancellationToken cancellationToken) =>
        ErpClient.PostAsJsonAsync("/admin/fail-mode", new { mode }, cancellationToken)
            .ContinueWith(t => t.Result.EnsureSuccessStatusCode(), cancellationToken, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);

    public StockBridgeDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<StockBridgeDbContext>();
        PersistenceSetup.Configure(options, StockBridgeConnectionString);
        return new StockBridgeDbContext(options.Options);
    }

    public ErpDbContext CreateErpDb() =>
        new(new DbContextOptionsBuilder<ErpDbContext>().UseNpgsql(ErpConnectionString).UseSnakeCaseNamingConvention().Options);

    public async Task<bool> HasPendingExternalWorkAsync(CancellationToken cancellationToken)
    {
        await using var erp = CreateErpDb();
        var undelivered = await erp.StockEvents.AnyAsync(e => e.DeliveredAt == null, cancellationToken);
        var webhooksInFlight = Shopify.Services.GetRequiredService<WebhookSender>().PendingCount > 0;
        return undelivered || webhooksInFlight;
    }

    public async ValueTask DisposeAsync()
    {
        await Worker.DisposeAsync();
        ApiClient.Dispose();
        ErpClient.Dispose();
        ShopifyClient.Dispose();
        await Shopify.DisposeAsync();
        await Erp.DisposeAsync();
        await Api.DisposeAsync();
        await _postgres.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class SyncCollection : ICollectionFixture<SyncEnvironment>
{
    public const string Name = "sync";
}
