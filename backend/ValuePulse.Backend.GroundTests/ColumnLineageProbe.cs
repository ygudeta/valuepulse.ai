using System.Net.Http.Headers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.Models.API.Explorer;

namespace GroundTests;

/// <summary>Probe: what Databricks returns for column lineage on industry.airlines. Runs when CL_OUT is set.</summary>
public class ColumnLineageProbe
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CL_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var conn = await db.Connections.FirstAsync(c => c.Id == 1);
        var repo = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Repository.DatabricksRepository>();
        var log = new List<string>();

        async Task Sql(string label, string sql)
        {
            try
            {
                var q = await repo.ExecuteQueryWithoutPaging(conn, new QueryRequestModel { Input = sql }, CancellationToken.None);
                if (q?.Success != true) { log.Add($"{label}: FAILED [{q?.ErrorMessage}] {System.Text.Json.JsonSerializer.Serialize(q)?[..Math.Min(400, System.Text.Json.JsonSerializer.Serialize(q).Length)]}"); return; }
                log.Add($"{label}: {string.Join(" | ", q.Output.Columns.Data.Select(c => c.Name))}");
                foreach (var r in q.Output.Rows.Data.Take(40)) log.Add("   " + string.Join(" | ", r.Select(v => v?.ToString())));
            }
            catch (Exception ex) { log.Add($"{label}: EXCEPTION {ex.Message[..Math.Min(300, ex.Message.Length)]}"); }
        }

        await Sql("column flows touching industry.airlines (target not null)",
            @"SELECT COUNT(*) AS flows, COUNT(DISTINCT target_table_full_name) AS target_tables, COUNT(DISTINCT source_table_full_name) AS source_tables
              FROM (SELECT DISTINCT source_table_full_name, source_column_name, target_table_full_name, target_column_name
                    FROM system.access.column_lineage
                    WHERE target_table_full_name IS NOT NULL AND source_table_full_name IS NOT NULL
                      AND ((source_table_catalog = 'industry' AND source_table_schema = 'airlines') OR (target_table_catalog = 'industry' AND target_table_schema = 'airlines'))
                      AND event_time >= current_timestamp() - INTERVAL 365 DAYS)");
        await Sql("sample flows",
            @"SELECT source_table_full_name, source_column_name, target_table_full_name, target_column_name, entity_type, MAX(event_time) AS last_seen
              FROM system.access.column_lineage
              WHERE target_table_full_name IS NOT NULL AND source_table_full_name IS NOT NULL
                AND ((source_table_catalog = 'industry' AND source_table_schema = 'airlines') OR (target_table_catalog = 'industry' AND target_table_schema = 'airlines'))
                AND event_time >= current_timestamp() - INTERVAL 365 DAYS
              GROUP BY ALL ORDER BY target_table_full_name, target_column_name LIMIT 30");
        await Sql("flows by table pair",
            @"SELECT source_table_full_name, target_table_full_name, COUNT(DISTINCT target_column_name) AS columns
              FROM system.access.column_lineage
              WHERE target_table_full_name IS NOT NULL AND source_table_full_name IS NOT NULL
                AND ((source_table_catalog = 'industry' AND source_table_schema = 'airlines') OR (target_table_catalog = 'industry' AND target_table_schema = 'airlines'))
                AND event_time >= current_timestamp() - INTERVAL 365 DAYS
              GROUP BY ALL ORDER BY 1, 2");
        // REST: one column
        using var http = new HttpClient { BaseAddress = new Uri(conn.Resource.Host.StartsWith("http") ? conn.Resource.Host : "https://" + conn.Resource.Host) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", conn.Auth.Credentials.Password);
        foreach (var (t, c) in Array.Empty<(string, string)>())
        {
            var res = await http.GetAsync($"/api/2.0/lineage-tracking/column-lineage?table_name={t}&column_name={c}");
            var body = await res.Content.ReadAsStringAsync();
            log.Add($"REST {t}.{c}: {(int)res.StatusCode} {body[..Math.Min(700, body.Length)]}");
        }
        File.WriteAllLines(outPath, log);
    }
}
