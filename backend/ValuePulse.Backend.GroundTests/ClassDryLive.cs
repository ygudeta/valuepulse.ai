using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class ClassDryLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CD_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        var names = (Environment.GetEnvironmentVariable("CD_TABLES") ?? "aircraft").Split(',');
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var acc = scope.ServiceProvider.GetService<IHttpContextAccessor>();
        if (acc != null) acc.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) };
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var repoSvc = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Services.RepositoryService>();
        var agent = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Connectors.AI.ColumnClassifierAgent>();
        var lines = new List<string>();
        var assets = db.Products.Where(p => p.Kit == "asset" && p.RepositoryId != null && p.CompanyId == 2).Select(p => new { p.Name, p.RepositoryId }).ToList();
        foreach (var t in names)
        {
            var tableId = "";
            foreach (var a in assets)
            {
                var tv = await graph.GetTableByIdAsync("Table/" + a.RepositoryId);
                if (tv?.Name == t && (tv.FullName ?? "").Contains("airlines")) { tableId = "Table/" + a.RepositoryId; break; }
            }
            if (tableId == "") { lines.Add($"## {t}: not found"); continue; }
            var dto = await graph.GetTableWithColumnsByIdAsync(tableId);
            var cols = dto.Columns.Select(c => new ValuePulse.Backend.Connectors.Model.UnifiedColumn { Name = c.Name, DataType = c.DataType, Description = c.Description, IsNullable = bool.TryParse(c.IsNullable, out var b) && b }).ToList();
            var rows = await repoSvc.GetSampleRowsAsync(tableId, 100);
            var samples = ValuePulse.Backend.Services.RepositoryService.SamplesByColumn(rows);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var outCols = await agent.ClassifyAsync(dto.Table.Name, cols, samples);
            lines.Add($"## {t} ({tableId}) · {rows?.Rows.Count ?? 0} sample rows · {sw.ElapsedMilliseconds} ms");
            foreach (var c in outCols)
            {
                var old = dto.Columns.First(x => x.Name == c.Name).Classification;
                var n = c.Classification;
                lines.Add($"- {c.Name} [{c.DataType}]\n    before: {old?.AttributeLabel}\n    after:  {n?.AttributeLabel} · {n?.Kind}{(n?.Unit != null ? " · " + n.Unit : "")} · {n?.Sensitivity}{(n?.Regulations?.Count > 0 ? " · " + string.Join("/", n.Regulations) : "")} · {n?.Method} {n?.Confidence:0.00}\n    why:    {n?.Evidence}{(n?.StorageIssue != null ? "\n    ⚠ " + n.StorageIssue : "")}{(n?.AllowedValues != null ? "\n    values: " + string.Join(", ", n.AllowedValues.Take(8)) : "")}");
            }
        }
        File.WriteAllLines(outPath, lines);
    }
}
