using System.Text.Json;

namespace StockBridge.Core.Integration;

public static class JsonDefaults
{
    public static JsonSerializerOptions Shopify { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static JsonSerializerOptions Web { get; } = new(JsonSerializerDefaults.Web);

    public static T Deserialize<T>(string? json, JsonSerializerOptions options) =>
        JsonSerializer.Deserialize<T>(json ?? throw new PermanentException("Message payload is empty."), options)
        ?? throw new PermanentException($"Payload could not be read as {typeof(T).Name}.");
}
