using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ValuePulse.Backend.API.Controllers;
using ValuePulse.Backend.Repository.Graph;

namespace GroundTests;

/// <summary>
/// One asset product per table of each local database connection (descriptions written by the company's AI default),
/// then a 360 product per database. Times every step. Runs when LPROD_OUT is set; skips what already exists.
/// </summary>
public class BirdProductsLive
{
    private sealed record TableRow(string key, string name, string schema, string? type);

    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("BPROD_OUT");
        if (string.IsNullOrWhiteSpace(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var graph = sp.GetRequiredService<ArangoGraphService>();
        var db = sp.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var log = new List<string>();
        const string dept = "vp_001df154-e638-40c2-a75d-4cd340c51871";
        // BPROD_CONNS: "10:formula_1:postgresql,11:superhero:mysql,..." → one 360 per BIRD database
        var plans = Environment.GetEnvironmentVariable("BPROD_CONNS")!.Split(',').Select(x => x.Split(':')).Select(p => (
            Conn: long.Parse(p[0]),
            // Oracle reads every schema it can see: only the BIRD schema (its login); elsewhere the database is the scope
            Schema: p.Length > 3 ? p[3] : p[2] == "oracledb" ? p[1].ToUpperInvariant() : "",
            Name: System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(p[1].Replace('_', ' ')) + " 360")).ToArray();
        foreach (var plan in plans)
        {
            var tables = await graph.QueryAsync<TableRow>(@"
                FOR d IN Database FILTER (d.connectionId || d.ConnectionId) == @conn
                FOR s IN 1..1 OUTBOUND d HasSchema FILTER @schema == '' || LOWER(s.name || s.Name) == LOWER(@schema)
                FOR t IN 1..1 OUTBOUND s HasTable FILTER t.removedAt == null
                SORT t.name RETURN { key: t._key, name: t.name || t.Name, schema: s.name || s.Name, type: t.tableType || t.TableType }",
                new Dictionary<string, object> { { "conn", plan.Conn.ToString() }, { "schema", plan.Schema } });
            // base tables only
            tables = tables.Where(t => !(t.type ?? "").Contains("VIEW", StringComparison.OrdinalIgnoreCase) && !t.name.StartsWith("v_", StringComparison.OrdinalIgnoreCase)).ToList();
            var existing = await db.Products.AsNoTracking().Where(p => p.CompanyId == 2 && p.ConnectionId == plan.Conn && p.Kit == "asset").ToListAsync();
            var todo = tables.Where(t => existing.All(p => p.RepositoryId != t.key)).ToList();
            log.Add($"conn {plan.Conn} {plan.Schema}: {tables.Count} tables, {existing.Count} assets exist, creating {todo.Count}");
            foreach (var t in todo)
            {
                var watch = Stopwatch.StartNew();
                var payload = JsonSerializer.SerializeToElement(new { name = t.name, status = "active", department = dept, connection = plan.Conn, repository = new[] { t.key } });
                try
                {
                    var res = await ActivatorUtilities.CreateInstance<ProductsController>(sp).Create("asset", payload);
                    var code = (res.Result as ObjectResult)?.StatusCode ?? 200;
                    var made = await db.Products.AsNoTracking().Where(p => p.CompanyId == 2 && p.RepositoryId == t.key).OrderByDescending(p => p.Id).FirstOrDefaultAsync();
                    log.Add($"  asset {t.name}: {code} in {watch.Elapsed.TotalSeconds:0.0}s → #{made?.Id} \"{made?.Name}\" | {made?.Note?.Replace('\n', ' ')[..Math.Min(140, made?.Note?.Length ?? 0)]}");
                }
                catch (Exception ex) { log.Add($"  asset {t.name}: FAILED in {watch.Elapsed.TotalSeconds:0.0}s: {ex.Message[..Math.Min(200, ex.Message.Length)]}"); }
            }
            var assets = await db.Products.AsNoTracking().Where(p => p.CompanyId == 2 && p.ConnectionId == plan.Conn && p.Kit == "asset").Select(p => p.Id).ToListAsync();
            if (await db.Products.AnyAsync(p => p.CompanyId == 2 && p.Kit == "360" && p.Name == plan.Name)) { log.Add($"  360 {plan.Name}: exists"); continue; }
            if (assets.Count == 0) { log.Add($"  360 {plan.Name}: skipped, no assets"); continue; }
            var w2 = Stopwatch.StartNew();
            try
            {
                var payload = JsonSerializer.SerializeToElement(new { name = plan.Name, status = "active", department = dept, assets = assets.Select(a => a.ToString()).ToList() });
                var res = await ActivatorUtilities.CreateInstance<ProductsController>(sp).Create("360", payload);
                var made = await db.Products.AsNoTracking().Where(p => p.CompanyId == 2 && p.Kit == "360").OrderByDescending(p => p.Id).FirstOrDefaultAsync();
                log.Add($"  360 {plan.Name}: {(res.Result as ObjectResult)?.StatusCode ?? 200} in {w2.Elapsed.TotalSeconds:0.0}s → #{made?.Id} \"{made?.Name}\" ({assets.Count} assets) | {made?.Note?.Replace('\n', ' ')[..Math.Min(180, made?.Note?.Length ?? 0)]}");
            }
            catch (Exception ex) { log.Add($"  360 {plan.Name}: FAILED in {w2.Elapsed.TotalSeconds:0.0}s: {ex.Message[..Math.Min(200, ex.Message.Length)]}"); }
        }
        File.WriteAllLines(outPath, log);
    }
}
