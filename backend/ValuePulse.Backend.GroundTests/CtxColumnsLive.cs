using Microsoft.Extensions.DependencyInjection;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;

namespace GroundTests;

/// <summary>What the chat context holds for one table (CTXCOL_PRODUCT, CTXCOL_TABLE): columns and dimensions. CTXCOL_OUT.</summary>
public class CtxColumnsLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CTXCOL_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var table = Environment.GetEnvironmentVariable("CTXCOL_TABLE")!;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sessions = scope.ServiceProvider.GetRequiredService<ISessionManager>();
        var req = new UserMessageRequest { SessionId = "ctxcol-" + Guid.NewGuid().ToString("N")[..6], Message = "x", ProductId = long.Parse(Environment.GetEnvironmentVariable("CTXCOL_PRODUCT")!), UserId = 2, TenantId = 2, RequestType = "Chat" };
        var ctx = await sessions.GetActiveContextForRequestAsync(req, req.SessionId);
        var log = new List<string> { $"views: {ctx.SemanticViews?.Count}, scoped tables: {ctx.ScopedMetadata?.Count}" };
        foreach (var v in ctx.SemanticViews ?? new())
        {
            if (!(v.Label ?? "").Contains(table, StringComparison.OrdinalIgnoreCase) && !(v.TableId ?? "").Contains(table, StringComparison.OrdinalIgnoreCase)) continue;
            log.Add($"view {v.Label} {v.TableId}: columns=[{string.Join(",", (v.Columns ?? new()).Select(c => c.Name))}] tableColumns=[{string.Join(",", v.TableColumns.Select(c => c.Name))}] dims=[{string.Join(",", (v.Dimensions ?? new()).Select(d => d.Name))}]");
        }
        foreach (var m in ctx.ScopedMetadata ?? new())
            if ((m.TableVertex?.Name ?? "").Equals(table, StringComparison.OrdinalIgnoreCase))
                log.Add($"scoped {m.TableVertex?.Name}: columns=[{string.Join(",", (m.ColumnVertices ?? new()).Select(c => c.Name))}]");
        File.WriteAllLines(outPath, log);
    }
}
