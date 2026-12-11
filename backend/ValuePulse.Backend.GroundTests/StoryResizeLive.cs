using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.Models.API.BI;
namespace GroundTests;
/// Re-sizes saved boards' story widgets with the current height estimate and moves what is below them.
public class StoryResizeLive
{
    [Fact]
    public async Task Run()
    {
        var ids = Environment.GetEnvironmentVariable("SR_BOARDS"); if (string.IsNullOrEmpty(ids)) return;
        var lines = new List<string>();
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        foreach (var id in ids.Split(','))
        {
            var board = await graph.GetBoardByIdAsync($"Board/{id}");
            foreach (var story in board.Widgets!.OfType<WidgetHtml>().Where(DashboardStory.IsStory).ToList())
            {
                var h = DashboardStory.Rows(story.Option?.Value ?? "", story.LayoutRole == DashboardStory.HeaderRole);
                var delta = h - story.Grid.H;
                if (delta == 0) continue;
                var page = DashboardPages.PageOf(board, story);
                foreach (var w in board.Widgets!.Where(w => w != story && DashboardPages.PageOf(board, w) == page && w.Grid != null && w.Grid.Y >= story.Grid.Y + story.Grid.H))
                    w.Grid.Y += delta;
                lines.Add($"{id} {page} {story.LayoutRole}: {story.Grid.H} -> {h}");
                story.Grid.H = h;
            }
            await graph.UpdateVertexAsync("Board", board.Key ?? id, board);
        }
        File.WriteAllLines(Environment.GetEnvironmentVariable("SR_OUT")!, lines);
    }
}
