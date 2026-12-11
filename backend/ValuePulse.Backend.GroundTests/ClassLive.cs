using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
namespace GroundTests;
public class ClassLive
{
    [Fact]
    public async Task Run()
    {
        var outPath = Environment.GetEnvironmentVariable("CL_OUT"); if (string.IsNullOrEmpty(outPath)) return;
        using var f = new DashboardLive.Factory();
        using var scope = f.Services.CreateScope();
        var acc = scope.ServiceProvider.GetService<IHttpContextAccessor>();
        if (acc != null) acc.HttpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "2"), new Claim("company_id", "2") }, "t")) };
        var db = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.AppDbContext>();
        var repoId = db.Products.Where(p => p.Name == "Airline Aircraft Fleet Inventory Product").Select(p => p.RepositoryId).First();
        var tableId = "Table/" + repoId;
        var graph = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Repository.Graph.ArangoGraphService>();
        var repoSvc = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Services.RepositoryService>();
        var dq = scope.ServiceProvider.GetRequiredService<ValuePulse.Backend.Services.DataQuality.DataQualityService>();
        var lines = new List<string> { "table " + tableId };
        var details = await repoSvc.GetRepositoryDetailsAsync(tableId);
        var json = JsonSerializer.Serialize(details, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var root = JsonDocument.Parse(json).RootElement;
        var col = root.GetProperty("definitions").EnumerateArray().First(d => d.GetProperty("name").GetString() == "age_years");
        var colId = "Column/" + col.GetProperty("id").GetString();
        async Task<string> RuleIds() => string.Join(",", (await graph.GetRulesForColumnAsync(colId)).Select(r => r.Key + (r.IsEnabled ? "" : "(off)")).OrderBy(x => x));
        var before = await RuleIds();
        lines.Add("rules before: " + before);
        // what the column editor sends (unchanged values)
        var body = new
        {
            definitions = new[] { new {
                id = col.GetProperty("id").GetString(),
                note = col.TryGetProperty("note", out var n) ? n.GetString() : null,
                tags = col.TryGetProperty("tags", out var t) && t.ValueKind == JsonValueKind.Array ? t.EnumerateArray().Select(x => x.GetString()).ToArray() : null,
                rules = col.GetProperty("rules").EnumerateArray().Select(r => new { id = r.GetProperty("id").GetString(), conditions = r.TryGetProperty("conditions", out var cs) && cs.ValueKind == JsonValueKind.Array ? cs.EnumerateArray().Select(c => new { id = c.GetProperty("id").GetString(), value = c.TryGetProperty("value", out var v) ? (object?)v : null }).ToArray() : Array.Empty<object>() }).ToArray(),
                classification = new { semantic = col.GetProperty("classification").GetProperty("semantic").GetProperty("key").GetString(), attribute = col.GetProperty("classification").GetProperty("attribute").GetProperty("key").GetString() },
            } }
        };
        var payload = JsonSerializer.Deserialize<ValuePulse.Backend.Models.API.Repository.DataQuality.RepositoryUpdatePayload>(JsonSerializer.Serialize(body))!;
        await dq.UpdateRepositoryDetailsAsync(tableId, payload);
        var after = await RuleIds();
        lines.Add("rules after unchanged save: " + after + (before == after ? "  ✓ same ids" : "  ✗ CHANGED"));
        var colV = await graph.GetVertexByIdAsync<ValuePulse.Backend.Models.Graph.ColumnVertex>(colId);
        lines.Add("stewardship after unchanged save: " + JsonSerializer.Serialize(colV.Stewardship));
        lines.Add("classification: " + colV.Classification?.AttributeKey);
        // sensitivity
        foreach (var k in new[] { "class.numeric", "class.lifecycle_state", "class.email_address", "class.credit_card", "class.monetary_amount", "class.ip_address", "class.file_name" })
            lines.Add($"IsSensitive({k}) = {ValuePulse.Backend.Models.Graph.ClassificationTaxonomy.IsSensitive(ValuePulse.Backend.Models.Graph.ClassificationTaxonomy.ResolveByAttributeKey(k))}");
        File.WriteAllLines(outPath, lines);
    }
}
