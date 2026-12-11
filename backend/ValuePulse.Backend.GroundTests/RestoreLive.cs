using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace GroundTests;

/// <summary>
/// Repairs after an interrupted ModelSwapLive / a view rebuild.
/// RESTORE_OVERRIDES = snapshot json written by ModelSwapLive: company 2 overrides are reset to exactly that.
/// RESTORE_RELS_DIR = folder of exported semantic YAML (VpExportLive): each table's joins are put back on its view
/// (merged, nothing removed). RESTORE_OUT = log file.
/// </summary>
public class RestoreLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("RESTORE_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        var log = new List<string>();
        using var f = new DashboardLive.Factory();

        if (Environment.GetEnvironmentVariable("RESTORE_OVERRIDES") is { Length: > 0 } snapPath)
        {
            var snap = JsonDocument.Parse(File.ReadAllText(snapPath)).RootElement.EnumerateArray().ToList();
            using var s = f.Services.CreateScope();
            var db = s.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
            var current = await db.AiComponentModelSelections.Where(x => x.CompanyId == 2).ToListAsync();
            db.AiComponentModelSelections.RemoveRange(current);
            await db.SaveChangesAsync();
            foreach (var x in snap)
                db.AiComponentModelSelections.Add(new AiComponentModelSelectionDb
                {
                    CompanyId = 2, ComponentId = x.GetProperty("ComponentId").GetString()!, ProviderId = x.GetProperty("ProviderId").GetString()!,
                    ModelId = x.GetProperty("ModelId").GetString()!,
                    Settings = x.TryGetProperty("Settings", out var st) && st.ValueKind == JsonValueKind.Object
                        ? JsonSerializer.Deserialize<Dictionary<string, object>>(st.GetRawText()) : null,
                });
            await db.SaveChangesAsync();
            log.Add($"overrides: removed {current.Count}, restored {snap.Count}");
        }

        if (Environment.GetEnvironmentVariable("RESTORE_RELS_DIR") is { Length: > 0 } dir)
        {
            foreach (var file in Directory.GetFiles(dir, "*.yaml").OrderBy(x => x))
            {
                // semantic_models entries: "  - table_name:" then "    table_id:", joins as "- target_table:" + condition + cardinality
                var byTable = new Dictionary<string, List<Relationship>>();
                string? table = null; Relationship? rel = null;
                foreach (var line in File.ReadAllLines(file))
                {
                    var m = Regex.Match(line, @"^    table_id: (\S+)");
                    if (m.Success) { table = m.Groups[1].Value; byTable[table] = new(); continue; }
                    m = Regex.Match(line, @"^\s+- target_table: (\S+)");
                    if (m.Success && table != null) { rel = new Relationship { TargetTableId = m.Groups[1].Value, Confidence = "Inferred" }; byTable[table].Add(rel); continue; }
                    m = Regex.Match(line, @"^\s+condition: ""(.*)""\s*$");
                    if (m.Success && rel != null) { rel.JoinExpression = m.Groups[1].Value.Replace("\\\"", "\""); continue; }
                    m = Regex.Match(line, @"^\s+cardinality: (\S+)");
                    if (m.Success && rel != null) { rel.Cardinality = m.Groups[1].Value; rel = null; }
                }
                int restored = 0, tables = 0;
                using var s = f.Services.CreateScope();
                var repo = s.ServiceProvider.GetRequiredService<ValuePulse.Backend.API.Service.ISemanticViewRepository>();
                foreach (var (tableId, rels) in byTable.Where(kv => kv.Value.Count > 0))
                {
                    var view = await repo.GetLatestViewForTableAsync(tableId);
                    if (view == null) { log.Add($"  no view for {tableId}"); continue; }
                    view.Relationships ??= new();
                    foreach (var r in rels.Where(r => !view.Relationships.Any(v => v.TargetTableId == r.TargetTableId && v.JoinExpression == r.JoinExpression)))
                    {
                        r.Name = $"{tableId}->{r.TargetTableId}";
                        view.Relationships.Add(r);
                        restored++;
                    }
                    await repo.SaveViewAsync(view);
                    tables++;
                }
                log.Add($"{Path.GetFileNameWithoutExtension(file)}: {restored} joins restored on {tables} tables");
            }
        }
        File.WriteAllLines(outPath, log);
    }
}
