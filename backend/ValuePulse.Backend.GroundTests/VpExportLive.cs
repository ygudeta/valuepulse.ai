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
        // VPEXPORT_STRUCTURED=1: structured columns (label, unit, observed, values, rule, points to)
        global::SemanticModelMapper.StructuredColumns = Environment.GetEnvironmentVariable("VPEXPORT_STRUCTURED") == "1";
        // VPEXPORT_LAYOUT = classic | profile-first | lean
        global::SemanticModelMapper.Layout = (Environment.GetEnvironmentVariable("VPEXPORT_LAYOUT") ?? "lean") switch
        {
            "profile-first" => global::SemanticModelMapper.ContextLayout.ProfileFirst,
            "lean" => global::SemanticModelMapper.ContextLayout.Lean,
            "profile-dims-measures" => global::SemanticModelMapper.ContextLayout.ProfileDimensionsMeasures,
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
            // VPEXPORT_BIRD_DIR: treat BIRD's human-written descriptions as person-certified column descriptions (in
            // memory only: nothing is saved, no column is marked certified in ValuePulse)
            if (Environment.GetEnvironmentVariable("VPEXPORT_BIRD_DIR") is { Length: > 0 } birdDir)
            {
                var desc = BirdDescriptions(Path.Combine(birdDir, db, "database_description"));
                void Certify(ValuePulse.Backend.Models.Graph.TableVertex? t, IEnumerable<ValuePulse.Backend.Models.Graph.ColumnVertex>? cols)
                {
                    if (t?.Name == null || cols == null) return;
                    foreach (var c in cols.Where(c => c?.Name != null))
                        if (desc.TryGetValue((t.Name.ToLowerInvariant(), c.Name.ToLowerInvariant()), out var text))
                        {
                            c.Description = text;
                            c.Stewardship ??= new ValuePulse.Backend.Models.Graph.ColumnStewardship();
                            c.Stewardship.DescriptionBy = "person";
                        }
                }
                foreach (var m in ctx.ScopedMetadata ?? new())
                {
                    Certify(m.TableVertex, m.ColumnVertices);
                    Certify(m.TableVertex, m.ColumnsWithProfiles?.Select(x => x.Column));
                }
            }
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

    /// <summary>BIRD description CSVs: (table, column) -> "description. Values: value description".</summary>
    private static Dictionary<(string, string), string> BirdDescriptions(string folder)
    {
        var map = new Dictionary<(string, string), string>();
        if (!Directory.Exists(folder)) return map;
        foreach (var file in Directory.GetFiles(folder, "*.csv"))
        {
            var table = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            var bytes = File.ReadAllBytes(file);
            string text;
            try { text = new System.Text.UTF8Encoding(false, true).GetString(bytes); }
            catch { text = System.Text.Encoding.Latin1.GetString(bytes); }
            var rows = ParseCsv(text.TrimStart('\uFEFF'));
            if (rows.Count < 2) continue;
            var h = rows[0].Select(x => x.Trim().ToLowerInvariant()).ToList();
            int I(string n) => h.IndexOf(n);
            foreach (var r in rows.Skip(1))
            {
                string F(string n) => I(n) >= 0 && I(n) < r.Count ? string.Join(" ", r[I(n)].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) : "";
                var col = F("original_column_name");
                if (col.Length == 0) continue;
                var parts = new List<string>();
                var name = F("column_name"); var d = F("column_description");
                if (name.Length > 0 && !name.Equals(col, StringComparison.OrdinalIgnoreCase)) parts.Add(name);
                if (d.Length > 0 && !d.Equals(name, StringComparison.OrdinalIgnoreCase)) parts.Add(d);
                var body = string.Join("; ", parts);
                var vals = F("value_description");
                if (vals.Length > 0) body += (body.Length > 0 ? ". " : "") + "Values: " + vals;
                if (body.Length > 0) map[(table, col.ToLowerInvariant())] = body;
            }
        }
        return map;
    }

    /// <summary>Minimal RFC 4180 reader (quoted fields may hold commas, quotes and newlines).</summary>
    private static List<List<string>> ParseCsv(string s)
    {
        var rows = new List<List<string>>(); var row = new List<string>(); var f = new System.Text.StringBuilder(); var q = false;
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (q) { if (ch == '"') { if (i + 1 < s.Length && s[i + 1] == '"') { f.Append('"'); i++; } else q = false; } else f.Append(ch); }
            else if (ch == '"') q = true;
            else if (ch == ',') { row.Add(f.ToString()); f.Clear(); }
            else if (ch == '\n' || ch == '\r') { if (ch == '\r' && i + 1 < s.Length && s[i + 1] == '\n') i++; row.Add(f.ToString()); f.Clear(); rows.Add(row); row = new(); }
            else f.Append(ch);
        }
        if (f.Length > 0 || row.Count > 0) { row.Add(f.ToString()); rows.Add(row); }
        return rows;
    }
}
