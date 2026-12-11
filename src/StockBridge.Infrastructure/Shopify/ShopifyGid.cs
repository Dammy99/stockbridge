using System.Globalization;

namespace StockBridge.Infrastructure.Shopify;

public static class ShopifyGid
{
    public static string Build(string type, long id) =>
        string.Create(CultureInfo.InvariantCulture, $"gid://shopify/{type}/{id}");

    public static long Parse(string? gid)
    {
        if (string.IsNullOrEmpty(gid))
        {
            return 0;
        }

        var separator = gid.LastIndexOf('/');
        var tail = separator >= 0 ? gid[(separator + 1)..] : gid;
        var query = tail.IndexOf('?', StringComparison.Ordinal);
        if (query >= 0)
        {
            tail = tail[..query];
        }

        return long.Parse(tail, CultureInfo.InvariantCulture);
    }

    public static string TopicEnum(string topic) => topic.Replace('/', '_').ToUpperInvariant();
}
