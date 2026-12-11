const string ClientId = "demo-client-id";
const string ClientSecret = "demo-client-secret";
const string ErpWebhookSecret = "demo-erp-webhook-secret";

var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres").WithDataVolume("stockbridge-postgres");
var database = postgres.AddDatabase("stockbridge");
var erpDatabase = postgres.AddDatabase("erp");

var api = builder.AddDotnetProject("api", "../StockBridge.Api/StockBridge.Api.csproj")
    .WithReference(database)
    .WaitFor(database)
    .WithEnvironment("Shopify__ClientSecret", ClientSecret)
    .WithEnvironment("Erp__WebhookSecret", ErpWebhookSecret)
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints();

var apiEndpoint = api.GetEndpoint("http");

var simulator = builder.AddDotnetProject("simulator", "../StockBridge.Simulator/StockBridge.Simulator.csproj")
    .WithEnvironment("Simulator__ClientId", ClientId)
    .WithEnvironment("Simulator__ClientSecret", ClientSecret)
    .WithEnvironment("Simulator__WebhookUrl", ReferenceExpression.Create($"{apiEndpoint}/webhooks/shopify"))
    .WithHttpHealthCheck("/health");

var erp = builder.AddDotnetProject("mock-erp", "../MockErp.Api/MockErp.Api.csproj")
    .WithReference(erpDatabase)
    .WaitFor(erpDatabase)
    .WithEnvironment("Erp__WebhookSecret", ErpWebhookSecret)
    .WithEnvironment("Erp__WebhookUrl", ReferenceExpression.Create($"{apiEndpoint}/webhooks/erp"))
    .WithHttpHealthCheck("/health");

api.WithEnvironment("Demo__SimulatorUrl", simulator.GetEndpoint("http"))
    .WithEnvironment("Demo__ErpUrl", erp.GetEndpoint("http"));

builder.AddDotnetProject("worker", "../StockBridge.Worker/StockBridge.Worker.csproj")
    .WithReference(database)
    .WithEnvironment("Shopify__AdminBaseUrl", simulator.GetEndpoint("http"))
    .WithEnvironment("Shopify__ClientId", ClientId)
    .WithEnvironment("Shopify__ClientSecret", ClientSecret)
    .WithEnvironment("Erp__BaseUrl", erp.GetEndpoint("http"))
    .WithEnvironment("Erp__WebhookSecret", ErpWebhookSecret)
    .WaitFor(api)
    .WaitFor(simulator)
    .WaitFor(erp);

builder.Build().Run();
