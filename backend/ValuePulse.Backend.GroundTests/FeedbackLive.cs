using System.Security.Claims;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Repository.Graph;

namespace GroundTests;

/// <summary>Live: feedback saved and listed, a benchmark item added and run through the agent. Runs when FB_OUT is set.</summary>
public class FeedbackLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("FB_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<PulseIqFeedbackService>();
        var graph = scope.ServiceProvider.GetRequiredService<ArangoGraphService>();
        var log = new List<string>();

        var fb = await svc.SaveFeedbackAsync(new AnswerFeedbackDoc { CompanyId = 2, ProductId = 18, UserId = 2, Question = "show me flight routes (test)", Answer = "test", Rating = "down", Comment = "test comment" });
        var listed = await svc.ListFeedbackAsync(2, 18, "down");
        log.Add($"feedback saved {fb.Key}; listed down: {listed.Count}, found: {listed.Any(x => x.Key == fb.Key)}, comment: {listed.FirstOrDefault(x => x.Key == fb.Key)?.Comment}");

        var item = await svc.AddBenchmarkAsync(new BenchmarkItemDoc
        {
            CompanyId = 2, ProductId = 18, CreatedBy = 2, Question = "show me flight routes", Metric = "Flights operated",
            Expected = new AnswerFiguresDto { Measure = "Flights operated", Rows = 305, Total = 100000, Average = 327.87, Max = 855, MaxLabel = "SEA → JFK" },
        }, fb.Key);
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2"), new Claim("scope", "products:productAIChat") }, "test"));
        var started = await svc.StartRunAsync(2, 18, user);
        log.Add($"benchmark run started for {started} item(s)");
        BenchmarkItemDoc? now = null;
        for (var i = 0; i < 60; i++)
        {
            await Task.Delay(5000);
            now = (await svc.ListBenchmarkAsync(2, 18)).FirstOrDefault(x => x.Key == item.Key);
            if (now?.LastStatus is "pass" or "fail" or "error") break;
        }
        log.Add($"benchmark result: {now?.LastStatus} | {now?.LastNote} | metric {now?.LastMetric} | rows {now?.LastFigures?.Rows} total {now?.LastFigures?.Total} max {now?.LastFigures?.Max}");

        // clean up the test rows
        await graph.DeleteDocumentAsync(PulseIqFeedbackService.FeedbackCollection, fb.Key!);
        foreach (var b in await svc.ListBenchmarkAsync(2, 18)) await svc.DeleteBenchmarkAsync(b.Key!);
        log.Add("cleanup done");
        File.WriteAllLines(outPath, log);
    }
}
