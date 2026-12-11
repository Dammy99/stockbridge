namespace StockBridge.Core.Messaging;

public sealed record CreateErpOrderCommand(long ShopifyOrderId);

public sealed record CancelErpOrderCommand(long ShopifyOrderId);

public sealed record PushStockCommand(string Sku);

public sealed record StockDriftCheckCommand(string Sku);
