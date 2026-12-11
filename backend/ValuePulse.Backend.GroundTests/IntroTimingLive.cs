using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace GroundTests;

/// <summary>Where the time goes when a product is picked in PulseIQ (INTRO_OUT; INTRO_PRODUCT, default 18).</summary>
public class IntroTimingLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("INTRO_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var product = Environment.GetEnvironmentVariable("INTRO_PRODUCT") ?? "18";
        using var f = new DashboardLive.Factory();
        var log = new List<string>();
        for (var round = 1; round <= 2; round++)
        {
            using var scope = f.Services.CreateScope();
            var sp = scope.ServiceProvider;
            var sessions = sp.GetRequiredService<ISessionManager>();
            var sw = Stopwatch.StartNew();
            var req = new UserMessageRequest
            {
                SessionId = Guid.NewGuid().ToString("N"),
                Message = "",
                TenantId = 2, UserId = 2, RequestType = "Chat",
                Sources = new List<global::SourceRequest> { new() { From = "product", Entity = product } },
            };
            var ctx = await sessions.GetActiveContextForRequestAsync(req, "timing-" + round);
            var tContext = sw.ElapsedMilliseconds; sw.Restart();
            var m = typeof(SearchHub).GetMethod("BuildProductIntroductionConversationAsync", BindingFlags.NonPublic | BindingFlags.Static)!;
            var task = (Task)m.Invoke(null, new object[] { sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<ArangoGraphService>(), sessions, "timing-" + round, long.Parse(product) })!;
            await task;
            var tIntro = sw.ElapsedMilliseconds;
            log.Add($"round {round}: context {tContext} ms (semantic views {ctx.SemanticViews?.Count}, datasets {ctx.Datasets?.Count}) · intro {tIntro} ms");
        }
        File.WriteAllLines(outPath, log);
    }
}
