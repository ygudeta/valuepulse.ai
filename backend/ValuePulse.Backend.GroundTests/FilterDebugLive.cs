using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class FilterDebugLive
{
    [Fact]
    public async Task Run()
    {
        var id = Environment.GetEnvironmentVariable("FD_BOARD"); if (string.IsNullOrEmpty(id)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Services.BoardFilteringService>();
        var key = Environment.GetEnvironmentVariable("FD_KEY")!; var val = Environment.GetEnvironmentVariable("FD_VAL")!;
        var board = await svc.ApplyFiltersAndGetBoardAsync(id, new() { [key] = new() { val } });
        var lines = new List<string> { "filters: " + JsonSerializer.Serialize(board.Filters) };
        foreach (var w in board.Widgets!.Take(Environment.GetEnvironmentVariable("FD_N") is { } n ? int.Parse(n) : 2))
            lines.Add($"## {w.Name}\n{w.Query}\n=> {JsonSerializer.Serialize((object)w)}");
        File.WriteAllLines(Environment.GetEnvironmentVariable("FD_OUT")!, lines);
    }
}
