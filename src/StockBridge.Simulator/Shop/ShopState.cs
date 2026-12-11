using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace StockBridge.Simulator.Shop;

public sealed record SetQuantityOutcome(bool Applied, int Current, ShopVariant? Variant);

public sealed class ShopState(IOptions<SimulatorOptions> options, IHostEnvironment environment, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Lock _gate = new();
    private readonly List<ShopProduct> _products = [];
    private readonly Dictionary<long, ShopOrder> _orders = [];
    private readonly Dictionary<string, BulkOperation> _bulkOperations = [];
    private readonly Dictionary<string, (string Fingerprint, SetQuantityOutcome Outcome)> _idempotency = [];
    private readonly HashSet<string> _tokens = [];
    private readonly List<WebhookSubscription> _subscriptions = [];
    private long _nextOrderId;
    private int _nextOrderNumber;
    private long _nextLineId;
    private int _nextBulkId;
    private double _throttleAvailable;
    private DateTimeOffset _throttleObservedAt;

    public string Currency { get; private set; } = "USD";

    public void Reset()
    {
        lock (_gate)
        {
            _products.Clear();
            _orders.Clear();
            _bulkOperations.Clear();
            _idempotency.Clear();
            _subscriptions.Clear();
            _tokens.Clear();
            var seed = clock.GetUtcNow().ToUnixTimeSeconds() % 10_000_000 * 1000;
            _nextOrderId = 5_000_000_000_000 + seed;
            _nextOrderNumber = 1000;
            _nextLineId = 6_000_000_000_000 + seed;
            _nextBulkId = 0;
            _throttleAvailable = options.Value.ThrottleMaximum;
            _throttleObservedAt = clock.GetUtcNow();
            LoadCatalog();
        }
    }

    public string IssueToken()
    {
        var token = $"shpat_{Guid.NewGuid():N}";
        lock (_gate)
        {
            _tokens.Add(token);
        }

        return token;
    }

    public bool IsValidToken(string? token)
    {
        lock (_gate)
        {
            return token is not null && _tokens.Contains(token);
        }
    }

    public (bool Allowed, double Available) Spend(double cost)
    {
        lock (_gate)
        {
            var settings = options.Value;
            var now = clock.GetUtcNow();
            var restored = (now - _throttleObservedAt).TotalSeconds * settings.ThrottleRestoreRate;
            _throttleAvailable = Math.Min(settings.ThrottleMaximum, _throttleAvailable + restored);
            _throttleObservedAt = now;

            if (_throttleAvailable < cost)
            {
                return (false, _throttleAvailable);
            }

            _throttleAvailable -= cost;
            return (true, _throttleAvailable);
        }
    }

    public IReadOnlyList<ShopProduct> Products
    {
        get
        {
            lock (_gate)
            {
                return [.. _products];
            }
        }
    }

    public IReadOnlyList<ShopVariant> Variants
    {
        get
        {
            lock (_gate)
            {
                return [.. _products.SelectMany(p => p.Variants)];
            }
        }
    }

    public IReadOnlyList<ShopOrder> Orders
    {
        get
        {
            lock (_gate)
            {
                return [.. _orders.Values.OrderByDescending(o => o.CreatedAt)];
            }
        }
    }

    public ShopVariant? FindByInventoryItem(long inventoryItemId)
    {
        lock (_gate)
        {
            return _products.SelectMany(p => p.Variants).FirstOrDefault(v => v.InventoryItemId == inventoryItemId);
        }
    }

    public ShopVariant? FindBySku(string sku)
    {
        lock (_gate)
        {
            return _products.SelectMany(p => p.Variants).FirstOrDefault(v => v.Sku == sku);
        }
    }

    public ShopOrder? FindOrder(long id)
    {
        lock (_gate)
        {
            return _orders.GetValueOrDefault(id);
        }
    }

    public (ShopOrder Order, IReadOnlyList<StockChange> Changes) CreateOrder(IReadOnlyList<(ShopVariant Variant, int Quantity)> lines)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            var changes = new List<StockChange>();
            var orderLines = new List<ShopOrderLine>();

            foreach (var (variant, quantity) in lines)
            {
                var before = variant.Available;
                variant.Available -= quantity;
                variant.UpdatedAt = now;
                changes.Add(new StockChange(variant, before, variant.Available));
                orderLines.Add(new ShopOrderLine(++_nextLineId, variant.Id, variant.InventoryItemId, variant.Sku, LineTitle(variant), quantity, variant.Price));
            }

            var order = new ShopOrder
            {
                Id = ++_nextOrderId,
                Name = string.Create(CultureInfo.InvariantCulture, $"#{++_nextOrderNumber}"),
                Currency = Currency,
                CreatedAt = now,
                UpdatedAt = now,
                Lines = orderLines
            };

            _orders[order.Id] = order;
            return (order, changes);
        }
    }

    public (ShopOrder? Order, IReadOnlyList<StockChange> Changes) CancelOrder(long orderId)
    {
        lock (_gate)
        {
            if (!_orders.TryGetValue(orderId, out var order) || order.CancelledAt is not null)
            {
                return (order, []);
            }

            var now = clock.GetUtcNow();
            order.CancelledAt = now;
            order.UpdatedAt = now;

            var changes = new List<StockChange>();
            foreach (var line in order.Lines)
            {
                var variant = _products.SelectMany(p => p.Variants).First(v => v.Id == line.VariantId);
                var before = variant.Available;
                variant.Available += line.Quantity;
                variant.UpdatedAt = now;
                changes.Add(new StockChange(variant, before, variant.Available));
            }

            return (order, changes);
        }
    }

    public StockChange? AdjustStock(long inventoryItemId, int delta)
    {
        lock (_gate)
        {
            var variant = _products.SelectMany(p => p.Variants).FirstOrDefault(v => v.InventoryItemId == inventoryItemId);
            if (variant is null)
            {
                return null;
            }

            var before = variant.Available;
            variant.Available = Math.Max(0, variant.Available + delta);
            variant.UpdatedAt = clock.GetUtcNow();
            return new StockChange(variant, before, variant.Available);
        }
    }

    public SetQuantityOutcome SetAvailable(long inventoryItemId, int quantity, int? changeFrom, string idempotencyKey, out bool parameterMismatch)
    {
        lock (_gate)
        {
            var fingerprint = string.Create(CultureInfo.InvariantCulture, $"{inventoryItemId}:{quantity}:{changeFrom}");
            if (_idempotency.TryGetValue(idempotencyKey, out var previous))
            {
                parameterMismatch = previous.Fingerprint != fingerprint;
                return previous.Outcome;
            }

            parameterMismatch = false;
            var variant = _products.SelectMany(p => p.Variants).FirstOrDefault(v => v.InventoryItemId == inventoryItemId);
            if (variant is null)
            {
                return new SetQuantityOutcome(false, 0, null);
            }

            SetQuantityOutcome outcome;
            if (changeFrom is { } expected && expected != variant.Available)
            {
                outcome = new SetQuantityOutcome(false, variant.Available, variant);
            }
            else
            {
                variant.Available = quantity;
                variant.UpdatedAt = clock.GetUtcNow();
                outcome = new SetQuantityOutcome(true, quantity, variant);
            }

            _idempotency[idempotencyKey] = (fingerprint, outcome);
            return outcome;
        }
    }

    public ShopProduct? TouchProduct(long productId)
    {
        lock (_gate)
        {
            var product = _products.FirstOrDefault(p => p.Id == productId);
            if (product is not null)
            {
                product.UpdatedAt = clock.GetUtcNow();
            }

            return product;
        }
    }

    public BulkOperation StartBulkOperation(Func<IReadOnlyList<ShopProduct>, (string Content, int Count)> render)
    {
        lock (_gate)
        {
            var (content, count) = render(_products);
            var now = clock.GetUtcNow();
            var operation = new BulkOperation(
                string.Create(CultureInfo.InvariantCulture, $"gid://shopify/BulkOperation/{++_nextBulkId}"),
                now,
                now + options.Value.BulkOperationDuration,
                content,
                count);

            _bulkOperations[operation.Id] = operation;
            return operation;
        }
    }

    public BulkOperation? FindBulkOperation(string id)
    {
        lock (_gate)
        {
            return _bulkOperations.GetValueOrDefault(id);
        }
    }

    public IReadOnlyList<WebhookSubscription> Subscriptions
    {
        get
        {
            lock (_gate)
            {
                return [.. _subscriptions];
            }
        }
    }

    public WebhookSubscription Subscribe(string topic, string uri)
    {
        lock (_gate)
        {
            var subscription = new WebhookSubscription(
                string.Create(CultureInfo.InvariantCulture, $"gid://shopify/WebhookSubscription/{_subscriptions.Count + 1}"),
                topic,
                uri);
            _subscriptions.Add(subscription);
            return subscription;
        }
    }

    private string LineTitle(ShopVariant variant)
    {
        var product = _products.First(p => p.Id == variant.ProductId).Title;
        return variant.Title == "Default" ? product : $"{product} / {variant.Title}";
    }

    private void LoadCatalog()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "catalog.json");
        if (!File.Exists(path))
        {
            path = Path.Combine(environment.ContentRootPath, "..", "..", "demo", "catalog.json");
        }

        var catalog = JsonSerializer.Deserialize<CatalogFile>(File.ReadAllText(path), Json)
            ?? throw new InvalidOperationException("Demo catalog is empty.");

        Currency = catalog.Currency;
        var now = clock.GetUtcNow();
        foreach (var item in catalog.Products)
        {
            var product = new ShopProduct { Id = item.Id, Title = item.Title, UpdatedAt = now };
            product.Variants.AddRange(item.Variants.Select(v => new ShopVariant
            {
                Id = v.Id,
                ProductId = item.Id,
                InventoryItemId = v.InventoryItemId,
                Sku = v.Sku,
                Title = v.Title,
                Price = v.Price,
                Available = v.Stock,
                UpdatedAt = now
            }));
            _products.Add(product);
        }
    }

    private sealed record CatalogFile(string Currency, IReadOnlyList<CatalogProduct> Products);

    private sealed record CatalogProduct(long Id, string Title, IReadOnlyList<CatalogVariant> Variants);

    private sealed record CatalogVariant(long Id, string? Sku, string Title, long InventoryItemId, decimal Price, int Stock);
}
