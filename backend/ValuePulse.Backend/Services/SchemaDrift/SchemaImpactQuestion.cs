using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.SchemaDrift;

/// <summary>A PulseIQ question like "what breaks if I remove the status column from orders?".</summary>
public sealed record SchemaQuestion(string Action, string Column, string Table);

/// <summary>
/// Answers "what breaks if I remove/rename/change a column" in PulseIQ with the same permission-filtered impact list as the
/// What-if view. Nothing is changed or stored. A table the asker may not read is answered as if it did not exist.
/// </summary>
public sealed class SchemaImpactQuestion
{
    private static readonly Regex Verb = new(@"\b(remove|drop|delete|rename|retype|change|alter|modify)\b", RegexOptions.IgnoreCase);
    private static readonly Regex Ask = new(@"\b(what|which|who|anything)\b.*\b(break|breaks|affected|impact|impacted|depend|depends|rest on|use|uses|stop working)\b", RegexOptions.IgnoreCase);
    private static readonly Regex Target = new(
        @"(?:the\s+)?[`""']?(?<col>[A-Za-z_][\w$]*)[`""']?\s+column\s+(?:from|in|of|on)\s+(?:the\s+)?(?:table\s+)?[`""']?(?<tab>[A-Za-z_][\w$.]*)[`""']?"
        + @"|column\s+[`""']?(?<col2>[A-Za-z_][\w$]*)[`""']?\s+(?:from|in|of|on)\s+(?:the\s+)?(?:table\s+)?[`""']?(?<tab2>[A-Za-z_][\w$.]*)[`""']?"
        + @"|\b(?:remove|drop|delete|rename|retype|change|alter|modify)\s+(?:the\s+)?[`""']?(?<col4>[A-Za-z_][\w$]*)[`""']?\s+(?:from|in|of|on)\s+(?:the\s+)?(?:table\s+)?[`""']?(?<tab4>[A-Za-z_][\w$.]*)[`""']?"
        + @"|[`""']?(?<col3>[A-Za-z_][\w$]*)\.(?<tab3>[A-Za-z_][\w$]*)[`""']?",
        RegexOptions.IgnoreCase);

    private readonly AppDbContext _db;
    private readonly ArangoGraphService _graph;
    private readonly ITableAccessGuard _tables;
    private readonly SchemaImpactService _impact;

    public SchemaImpactQuestion(AppDbContext db, ArangoGraphService graph, ITableAccessGuard tables, SchemaImpactService impact)
    { _db = db; _graph = graph; _tables = tables; _impact = impact; }

    /// <summary>Reads the question; null when it is not a column-change question.</summary>
    public static SchemaQuestion? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || !Ask.IsMatch(text)) return null;
        var v = Verb.Match(text);
        if (!v.Success) return null;
        var m = Target.Match(text);
        if (!m.Success) return null;
        var col = m.Groups["col"].Success ? m.Groups["col"].Value : m.Groups["col2"].Success ? m.Groups["col2"].Value : m.Groups["col4"].Success ? m.Groups["col4"].Value : m.Groups["col3"].Value;
        var tab = m.Groups["tab"].Success ? m.Groups["tab"].Value : m.Groups["tab2"].Success ? m.Groups["tab2"].Value : m.Groups["tab4"].Success ? m.Groups["tab4"].Value : m.Groups["tab3"].Value;
        if (col.Length == 0 || tab.Length == 0) return null;
        var word = v.Value.ToLowerInvariant();
        var action = word is "rename" ? "rename" : word is "retype" or "change" or "alter" or "modify" ? "retype" : "remove";
        return new SchemaQuestion(action, col, tab);
    }

    /// <summary>
    /// Markdown answer for the asker, or null when the question is not about a column or the table is not one they can read.
    /// A table the asker may not read (or another company's) gets no answer here at all, so nothing about its columns or what
    /// rests on it is told; the question then goes on to the ordinary, permission-filtered search.
    /// </summary>
    public async Task<string?> AnswerAsync(long companyId, long userId, ClaimsPrincipal user, string query, CancellationToken ct)
    {
        var q = Parse(query);
        if (q == null) return null;
        var key = await ResolveTableAsync(companyId, user, q.Table, ct);
        if (key == null) return null;
        // the same check the REST endpoints make, on the very key the impact is computed for
        if (await _tables.DenyReasonAsync(key, "repositoryDetailsRead", user, ct) != null) return null;
        var r = await _impact.ImpactAsync(companyId, userId, user, key, new[] { q.Column }, ct);
        return Render(q, r);
    }

    private async Task<string?> ResolveTableAsync(long companyId, ClaimsPrincipal user, string name, CancellationToken ct)
    {
        const string aql = "FOR t IN Table FILTER LOWER(t.name) == @n OR LOWER(t.fullName) == @n LIMIT 25 RETURN t._key";
        var keys = await _graph.QueryAsync<string>(aql, new Dictionary<string, object> { ["n"] = name.ToLowerInvariant() });
        var candidates = new List<(string Key, long ConnectionId)>();
        foreach (var key in keys)
        {
            var db = await _graph.GetDatabaseByTableIdAsync("Table/" + key);
            if (long.TryParse(db?.ConnectionId, out var cid)) candidates.Add((key, cid));
        }
        return await FirstReadableAsync(_db, _tables, companyId, user, candidates, ct);
    }

    /// <summary>The first candidate table that is on one of the company's connections and that the asker may read; null when none.</summary>
    public static async Task<string?> FirstReadableAsync(AppDbContext db, ITableAccessGuard tables, long companyId, ClaimsPrincipal user,
        IEnumerable<(string Key, long ConnectionId)> candidates, CancellationToken ct)
    {
        foreach (var (key, cid) in candidates)
        {
            if (!await db.Connections.AsNoTracking().AnyAsync(c => c.Id == cid && c.CompanyId == companyId, ct)) continue;
            if (await tables.DenyReasonAsync(key, "repositoryDetailsRead", user, ct) != null) continue;
            return key;
        }
        return null;
    }

    public static string Render(SchemaQuestion q, ImpactResult r)
    {
        var verb = q.Action switch { "rename" => "rename", "retype" => "change the type of", _ => "remove" };
        var sb = new StringBuilder();
        sb.AppendLine($"If you {verb} **{q.Column}** in **{q.Table}**, this is what rests on it (nothing was changed):");
        sb.AppendLine();
        if (r.Items.Count == 0) sb.AppendLine("- No tables, data products, KPIs, semantic models, boards or documents that you can open were found.");
        foreach (var i in r.Items)
            sb.AppendLine($"- {i.Type}: **{i.Name}**{(string.IsNullOrEmpty(i.Owner) ? "" : $" (owner {i.Owner})")}, {i.Why}");
        if (r.Hidden > 0) sb.AppendLine($"\n{r.Hidden} more item{(r.Hidden == 1 ? "" : "s")} you do not have access to {(r.Hidden == 1 ? "is" : "are")} also affected.");
        sb.AppendLine("\n" + r.Basis);
        return sb.ToString();
    }
}
