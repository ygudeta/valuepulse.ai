using Microsoft.Extensions.DependencyInjection;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;

namespace GroundTests;

/// <summary>Builds value dictionaries (distinct values, counts, AI-drafted meanings) for every table of the given products.
/// VALUES_PRODUCTS = "136,147,...", VALUES_OUT = log file, VALUES_NO_AI=1 to skip meanings.</summary>
public class ValueDictLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("VALUES_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var draft = Environment.GetEnvironmentVariable("VALUES_NO_AI") != "1";
        using var f = new DashboardLive.Factory();
        var log = new List<string>();
        foreach (var pid in Environment.GetEnvironmentVariable("VALUES_PRODUCTS")!.Split(',').Select(long.Parse))
        {
            List<string> keys;
            using (var scope = f.Services.CreateScope())
            {
                var sessions = scope.ServiceProvider.GetRequiredService<ISessionManager>();
                var req = new UserMessageRequest { SessionId = "values-" + Guid.NewGuid().ToString("N")[..6], Message = "x", ProductId = pid, UserId = 2, TenantId = 2, RequestType = "Chat" };
                var ctx = await sessions.GetActiveContextForRequestAsync(req, req.SessionId);
                keys = ctx.ScopedMetadata.Select(m => m.TableVertex.Key).Where(k => k != null).Distinct().ToList();
            }
            foreach (var key in keys)
            {
                using var scope = f.Services.CreateScope();
                var svc = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.ValueDictionaryService>();
                try
                {
                    var r = await svc.BuildForTableAsync(key, draft, 2);
                    log.Add($"product {pid} {r.Table}: {r.Dictionaries} dictionaries, {r.Meanings} meanings{(r.Notes.Count > 0 ? " | " + string.Join("; ", r.Notes) : "")}");
                }
                catch (Exception ex) { log.Add($"product {pid} {key}: ERROR {ex.GetType().Name}: {ex.Message}"); }
                File.WriteAllLines(outPath, log);
            }
        }
    }
}
