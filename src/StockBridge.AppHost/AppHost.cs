var builder = DistributedApplication.CreateBuilder(args);

var postgres = builder.AddPostgres("postgres").WithDataVolume("stockbridge-postgres");
var database = postgres.AddDatabase("stockbridge");

var api = builder.AddDotnetProject("api", "../StockBridge.Api/StockBridge.Api.csproj")
    .WithReference(database)
    .WaitFor(database)
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("worker", "../StockBridge.Worker/StockBridge.Worker.csproj")
    .WithReference(database)
    .WaitFor(api);

builder.Build().Run();
