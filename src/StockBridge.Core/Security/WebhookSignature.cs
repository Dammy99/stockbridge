using System.Security.Cryptography;
using System.Text;

namespace StockBridge.Core.Security;

public static class WebhookSignature
{
    public static string Compute(ReadOnlySpan<byte> body, string secret)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body);
        return Convert.ToBase64String(hash);
    }

    public static bool IsValid(ReadOnlySpan<byte> body, string secret, string? signature)
    {
        if (string.IsNullOrWhiteSpace(signature) || string.IsNullOrEmpty(secret))
        {
            return false;
        }

        Span<byte> provided = stackalloc byte[64];
        if (!Convert.TryFromBase64String(signature.Trim(), provided, out var written) || written != 32)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body);
        return CryptographicOperations.FixedTimeEquals(expected, provided[..written]);
    }
}
