using System.Security.Cryptography;
using System.Text;
using StockBridge.Core.Security;

namespace StockBridge.Core.Tests;

[Trait("Category", "Unit")]
public sealed class WebhookSignatureTests
{
    private const string Secret = "shpss_test_secret";
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("""{"id":820982911946154508,"name":"#1001"}""");

    [Fact]
    public void Accepts_signature_computed_like_shopify()
    {
        var signature = Convert.ToBase64String(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Body));

        WebhookSignature.IsValid(Body, Secret, signature).ShouldBeTrue();
    }

    [Fact]
    public void Rejects_signature_made_with_another_secret()
    {
        var signature = WebhookSignature.Compute(Body, "another-secret");

        WebhookSignature.IsValid(Body, Secret, signature).ShouldBeFalse();
    }

    [Fact]
    public void Rejects_tampered_body()
    {
        var signature = WebhookSignature.Compute(Body, Secret);
        var tampered = Encoding.UTF8.GetBytes("""{"id":820982911946154508,"name":"#1002"}""");

        WebhookSignature.IsValid(tampered, Secret, signature).ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64 at all")]
    [InlineData("c2hvcnQ=")]
    public void Rejects_missing_or_malformed_signature(string? signature) =>
        WebhookSignature.IsValid(Body, Secret, signature).ShouldBeFalse();

    [Fact]
    public void Rejects_everything_when_secret_is_not_configured() =>
        WebhookSignature.IsValid(Body, string.Empty, WebhookSignature.Compute(Body, string.Empty)).ShouldBeFalse();
}
