using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace StockBridge.Infrastructure.Persistence;

internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<StockBridgeDbContext>
{
    public StockBridgeDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<StockBridgeDbContext>();
        PersistenceSetup.Configure(options, "Host=localhost;Database=stockbridge;Username=postgres;Password=postgres");
        return new StockBridgeDbContext(options.Options);
    }
}
