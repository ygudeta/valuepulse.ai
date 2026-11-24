using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Repository.Graph;
namespace GroundTests;
/// <summary>Removes one test board created by these groundtests (DEL_BOARD = key; name must start with "ZZ test").</summary>
public class DeleteTestBoardLive
{
    [Fact]
    public async Task Run()
    {
        var key = Environment.GetEnvironmentVariable("DEL_BOARD");
        if (string.IsNullOrWhiteSpace(key)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ArangoGraphService>();
        var removed = await graph.QueryAsync<string>(@"FOR b IN Board FILTER b._key == @k AND STARTS_WITH(b.name, 'ZZ test') REMOVE b IN Board RETURN OLD.name", new Dictionary<string, object> { { "k", key } });
        Assert.Single(removed);
    }
}
