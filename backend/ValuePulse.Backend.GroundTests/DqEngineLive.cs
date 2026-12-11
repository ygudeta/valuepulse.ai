using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class DqEngineLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("DQ_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var graph = sp.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var gen = sp.GetRequiredService<ValuePulse.Backend.Connectors.AI.ProfilingQueryGeneratorAgent>();
        var job = sp.GetRequiredService<ValuePulse.Backend.API.Service.Jobs.QualityJobService>();
        var tableId = "Table/***REMOVED***";
        var table = await graph.GetTableByIdAsync(tableId);
        var dbv = await graph.GetDatabaseByTableIdAsync(tableId);
        var conn = await db.Connections.FindAsync(long.Parse(dbv.ConnectionId));
        var dto = await graph.GetTableWithColumnsByIdAsync(tableId);
        ValuePulse.Backend.Models.Graph.DataQuality.DQRuleVertex R(string key, string type, string col, object cond, string sev = "warning") =>
            new() { Key = key, Id = "DQRule/" + key, RuleDefinitionId = type, TargetType = "Column", TargetName = col, ConfiguredConditionsJson = JsonSerializer.Serialize(cond), IsEnabled = true, Severity = sev };
        var rules = new List<ValuePulse.Backend.Models.Graph.DataQuality.DQRuleVertex>
        {
            R("t1", "completeness", "status", new { nullCheck = "enabled", maxMissing = 0 }, "blocking"),
            R("t2", "uniqueness", "aircraft_id", new { }, "blocking"),
            R("t3", "plausibility", "age_years", new { minValue = 0, maxValue = 25 }),
            R("t4", "conformity", "status", new { allowedValues = new[] { "active", "maintenance" } }),
            R("t5", "timeliness", "ingestion_timestamp", new { maxAgeDays = 1 }),
            R("t6", "plausibility", "economy_seats", new { minValue = 0 }),
            R("t7", "uniqueness", "manufacturer", new { maxDuplicatePercent = 50 }),
            R("t8", "consistency", "capacity", new { checkAcrossSystems = "no" }),
            R("t9", "validity", "aircraft_type", new { lookupTable = "industry.airlines.aircraft", lookupField = "aircraft_type" }),
            R("t10", "conformity", "aircraft_id", new { format = "^N[0-9]{3}[A-Z]{2}$" }),
        };
        var cols = dto.Columns.Where(c => rules.Any(r => r.TargetName == c.Name)).ToList();
        var unified = new ValuePulse.Backend.Connectors.Model.UnifiedTable { Database = table.DataBaseName, Schema = table.SchemaName, Name = table.Name, Columns = cols.Select(c => new ValuePulse.Backend.Connectors.Model.UnifiedColumn { Name = c.Name, DataType = c.DataType }).ToList() };
        var dialect = ValuePulse.Backend.Connectors.SqLGlot.SqlDialectMapper.ToSqlGlotString(ValuePulse.Backend.Connectors.SqLGlot.SqlDialectMapper.MapPlatformToSqlDialect(conn!.PlatformName)!.Value);
        var sql = gen.GenerateProfilingQuery(unified, dialect, rules);
        var t = job.GetType();
        var exec = t.GetMethod("ExecutePlatformQueryAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var result = await (dynamic)exec.Invoke(job, new object[] { conn, sql, tableId, dialect })!;
        var parse = t.GetMethod("ParseSnapshots", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var snaps = (List<(string name, ValuePulse.Backend.Models.Graph.DataQuality.ColumnProfileSnapshotVertex snapshot)>)parse.Invoke(job, new object[] { result })!;
        var lookup = t.GetMethod("AddLookupCountsAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        await (Task)lookup.Invoke(job, new object[] { conn, table, unified, dialect, tableId, rules, snaps })!;
        var lines = new List<string> { $"dialect {dialect}" };
        foreach (var (n, s) in snaps) lines.Add($"  {n}: total={s.TotalCount} nulls={s.NullCount} distinct={s.DistinctCount} min={s.MinValue} max={s.MaxValue} metrics={JsonSerializer.Serialize(s.RuleMetrics)}");
        foreach (var r in rules)
        {
            var snap = snaps.First(x => x.name == r.TargetName).snapshot;
            var o = ValuePulse.Backend.Services.DataQuality.DataQualityRuleEvaluator.EvaluateDetailed(r, snap, snap.TotalCount);
            lines.Add($"{r.Key} {r.RuleDefinitionId,-12} {r.TargetName,-20} [{r.Severity}] {o.Status,-11} rows={o.FailingRows} · {o.Detail}");
        }
        File.WriteAllLines(outPath, lines);
    }
}
