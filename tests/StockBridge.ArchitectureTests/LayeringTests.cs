using ArchUnitNET.Domain;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnitV3;
using StockBridge.Core.Messaging;
using StockBridge.Infrastructure.Persistence;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace StockBridge.ArchitectureTests;

[Trait("Category", "Architecture")]
public sealed class LayeringTests
{
    private static readonly Architecture Architecture = new ArchLoader()
        .LoadAssemblies(
            typeof(IInboxHandler).Assembly,
            typeof(StockBridgeDbContext).Assembly,
            typeof(StockBridge.Api.DatabaseMigrator).Assembly,
            typeof(StockBridge.Worker.Services.SchemaGate).Assembly)
        .Build();

    private static readonly IObjectProvider<IType> Core =
        Types().That().ResideInNamespaceMatching(@"^StockBridge\.Core(\..*)?$").As("Core");

    [Theory]
    [InlineData(@"^StockBridge\.Infrastructure(\..*)?$")]
    [InlineData(@"^StockBridge\.Api(\..*)?$")]
    [InlineData(@"^StockBridge\.Worker(\..*)?$")]
    [InlineData(@"^Npgsql(\..*)?$")]
    [InlineData(@"^Microsoft\.AspNetCore(\..*)?$")]
    public void Core_does_not_depend_on_outer_layers_or_frameworks(string forbidden) =>
        Types().That().Are(Core)
            .Should().NotDependOnAny(Types().That().ResideInNamespaceMatching(forbidden))
            .Check(Architecture);

    [Fact]
    public void Infrastructure_does_not_depend_on_hosts() =>
        Types().That().ResideInNamespaceMatching(@"^StockBridge\.Infrastructure(\..*)?$")
            .Should().NotDependOnAny(Types().That().ResideInNamespaceMatching(@"^StockBridge\.(Api|Worker)(\..*)?$"))
            .Check(Architecture);

    [Fact]
    public void Message_handlers_live_in_core() =>
        Classes().That().ImplementInterface(typeof(IInboxHandler)).Or().ImplementInterface(typeof(IOutboxHandler))
            .Should().ResideInNamespace("StockBridge.Core.Handlers")
            .AndShould().BeSealed()
            .Check(Architecture);

    [Fact]
    public void Api_and_worker_do_not_depend_on_each_other()
    {
        Types().That().ResideInNamespaceMatching(@"^StockBridge\.Api(\..*)?$")
            .Should().NotDependOnAny(Types().That().ResideInNamespaceMatching(@"^StockBridge\.Worker(\..*)?$"))
            .Check(Architecture);

        Types().That().ResideInNamespaceMatching(@"^StockBridge\.Worker(\..*)?$")
            .Should().NotDependOnAny(Types().That().ResideInNamespaceMatching(@"^StockBridge\.Api(\..*)?$"))
            .Check(Architecture);
    }
}
