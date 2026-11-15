using Microsoft.Extensions.DependencyInjection;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using ValuePulse.Backend.Models.Graph.DTO;

namespace GroundTests;

/// <summary>ContextLift export: the semantic-model YAML the SQL generator sees for each product (no question involved).
/// VPEXPORT_OUT = folder, VPEXPORT = "productId:db,productId:db,...". Writes &lt;db&gt;.yaml per product.</summary>
public class VpExportLive
{
    [Fact]
    public async Task Run()
    {
        var outDir = Environment.GetEnvironmentVariable("VPEXPORT_OUT");
        if (string.IsNullOrWhiteSpace(outDir)) return;
        Directory.CreateDirectory(outDir);
        // VPEXPORT_DETAIL=0 exports the control version (columns as name and type only)
        global::SemanticModelMapper.IncludeColumnDetail = Environment.GetEnvironmentVariable("VPEXPORT_DETAIL") != "0";
        // VPEXPORT_LAYOUT = classic | profile-first | lean
        global::SemanticModelMapper.Layout = (Environment.GetEnvironmentVariable("VPEXPORT_LAYOUT") ?? "lean") switch
        {
            "profile-first" => global::SemanticModelMapper.ContextLayout.ProfileFirst,
            "lean" => global::SemanticModelMapper.ContextLayout.Lean,
            "classic" => global::SemanticModelMapper.ContextLayout.Classic,
            _ => global::SemanticModelMapper.ContextLayout.Lean,
        };
        using var f = new DashboardLive.Factory();
        foreach (var pair in Environment.GetEnvironmentVariable("VPEXPORT")!.Split(','))
        {
            var (pid, db) = (long.Parse(pair.Split(':')[0]), pair.Split(':')[1]);
            using var scope = f.Services.CreateScope();
            var sessions = scope.ServiceProvider.GetRequiredService<ISessionManager>();
            var req = new UserMessageRequest { SessionId = "vpexport-" + Guid.NewGuid().ToString("N")[..6], Message = "x", ProductId = pid, UserId = 2, TenantId = 2, RequestType = "Chat" };
            var ctx = await sessions.GetActiveContextForRequestAsync(req, req.SessionId);
            // same assembly as SqlGenerationTool (product path, no scoped YAML)
            var views = new List<SemanticViewWithProfilesDto>();
            foreach (var view in ctx.SemanticViews ?? new())
            {
                var physical = ctx.ScopedMetadata?.FirstOrDefault(m => global::SemanticModelMapper.IsTable(m, view.TableId));
                if ((view.Columns == null || view.Columns.Count == 0) && physical?.ColumnsWithProfiles?.Count > 0)
                    view.Columns = physical.ColumnsWithProfiles.Select(c => c.Column).Where(c => c != null).ToList();
                views.Add(new SemanticViewWithProfilesDto
                {
                    View = view,
                    Profiles = physical?.ColumnsWithProfiles.Select(c => c.Profile).Where(p => p != null).ToList()
                               ?? new List<ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex>()
                });
            }
            foreach (var v in views)
            {
                var nNames = global::SemanticModelMapper.ColumnNamesOf(v.View, ctx.ScopedMetadata).Count;
                File.AppendAllText(Path.Combine(outDir, "_cols.txt"), $"{db} {v.View.Label} tableId={v.View.TableId} cols={v.View.Columns?.Count} tableCols={v.View.TableColumns?.Count} names={nNames} scopedIds=[{string.Join(" | ", (ctx.ScopedMetadata ?? new()).Take(2).Select(m => m.TableVertex?.Id + "/" + m.TableVertex?.Key + "/" + m.TableVertex?.Name + " cv=" + m.ColumnVertices?.Count + " cwp=" + m.ColumnsWithProfiles?.Count))}]\n");
            }
            var dialect = Environment.GetEnvironmentVariable("VPEXPORT_DIALECT") ?? "sqlite";
            var yaml = global::SemanticModelMapper.ToSemanticModelYaml(views, ctx.Datasets, dialect, ctx.ScopedMetadata, ctx.PrimaryConceptTableIds);
            File.WriteAllText(Path.Combine(outDir, db + ".yaml"), yaml);
            File.AppendAllText(Path.Combine(outDir, "_log.txt"), $"{db} product {pid} platform {ctx.Connection?.PlatformName}: views {views.Count}, tables {ctx.ScopedMetadata?.Count}, chars {yaml.Length}\n");
        }
    }
}
