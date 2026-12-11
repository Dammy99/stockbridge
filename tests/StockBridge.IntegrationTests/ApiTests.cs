using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using StockBridge.IntegrationTests.Infrastructure;

namespace StockBridge.IntegrationTests;

[Collection(SyncCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ApiTests(SyncEnvironment environment) : SyncTestBase(environment)
{
    [Fact]
    public async Task Api_requires_authentication()
    {
        var response = await Env.ApiClient.GetAsync("/api/overview", Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Api_key_gives_access_to_overview_and_inventory()
    {
        using var client = AuthorizedClient();

        var overview = await client.GetFromJsonAsync<JsonElement>("/api/overview", Ct);
        overview.GetProperty("flaggedProducts").GetInt32().ShouldBe(3);

        var inventory = await client.GetFromJsonAsync<JsonElement>("/api/inventory", Ct);
        inventory.GetArrayLength().ShouldBe(30);
    }

    [Fact]
    public async Task Second_reconciliation_request_is_rejected_while_one_is_active()
    {
        using var client = AuthorizedClient();

        var first = await client.PostAsync("/api/jobs/reconcile", null, Ct);
        var second = await client.PostAsync("/api/jobs/reconcile", null, Ct);

        first.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        await Env.Worker.SettleAsync(Ct, TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task Dead_letter_can_be_retried_through_the_api()
    {
        using var client = AuthorizedClient();
        await Env.SetErpModeAsync("Error500", Ct);
        await PlaceOrderAsync(("ECS", 1));
        var deadLettered = await RunUntilAsync(async () =>
            (await OutboxAsync()).Any(m => m.Status == Core.Domain.MessageStatus.DeadLettered), TimeSpan.FromSeconds(30));
        deadLettered.ShouldBeTrue();

        await Env.SetErpModeAsync("Off", Ct);
        var failed = (await OutboxAsync()).First(m => m.Status == Core.Domain.MessageStatus.DeadLettered);
        var retry = await client.PostAsync($"/api/events/outbox/{failed.Id}/retry", null, Ct);
        retry.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        await Env.Worker.SettleAsync(Ct);

        (await ErpOrdersAsync()).Count.ShouldBe(1);
    }

    private HttpClient AuthorizedClient()
    {
        var client = Env.Api.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", SyncEnvironment.ApiKey);
        return client;
    }
}
