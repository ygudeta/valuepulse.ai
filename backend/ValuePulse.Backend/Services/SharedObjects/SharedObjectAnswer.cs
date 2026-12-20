using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.SharedObjects;

/// <summary>
/// A PulseIQ question that needs two or three products joined by a shared object ("revenue for customers with open
/// complaints"). Each product is asked on its own as the person asking, summed up to the key and bounded; only those small
/// results are joined here, so one-to-many links can't multiply a total and no table is copied between connections.
/// </summary>
public sealed class SharedObjectAnswer
{
    private static readonly HashSet<string> Noise = new() { "factory", "test", "the", "of", "and" };
    private static readonly HashSet<string> Generic = new() { "id", "name", "status", "type", "date", "created", "updated", "code", "key", "description", "at", "by" };
    private const int ShownRows = 25;

    private readonly AppDbContext _db;
    private readonly ICurrentUserContext _me;
    private readonly IResourceAccessEvaluator _access;
    private readonly ISharedObjectCatalog _catalog;
    private readonly ISharedObjectRunner _runner;
    private readonly SharedObjectLimits _limits;

    public SharedObjectAnswer(AppDbContext db, ICurrentUserContext me, IResourceAccessEvaluator access, ISharedObjectCatalog catalog, ISharedObjectRunner runner, SharedObjectLimits limits)
    { _db = db; _me = me; _access = access; _catalog = catalog; _runner = runner; _limits = limits; }

    public static string? Norm(object? v) => v switch
    {
        null or DBNull => null,
        decimal d => d.ToString("0.############################", CultureInfo.InvariantCulture),
        double d => d == Math.Floor(d) && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString("R", CultureInfo.InvariantCulture),
        float f => f == Math.Floor(f) ? ((long)f).ToString(CultureInfo.InvariantCulture) : f.ToString("R", CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture)?.Trim(),
        _ => v.ToString()?.Trim(),
    };

    // ---- reading the question

    private static IEnumerable<string> Pieces(string name) =>
        Regex.Split(Regex.Replace(name, "([a-z0-9])([A-Z])", "$1 $2"), @"[^A-Za-z0-9]+").Select(x => x.ToLowerInvariant()).Where(x => x.Length > 0);

    private static string Singular(string t) => t.EndsWith("ies") && t.Length > 4 ? t[..^3] + "y" : t.EndsWith("s") && !t.EndsWith("ss") && t.Length > 3 ? t[..^1] : t;

    private static HashSet<string> Words(string q)
    {
        var set = new HashSet<string>();
        foreach (Match m in Regex.Matches(q.ToLowerInvariant(), "[a-z0-9]+")) { set.Add(m.Value); set.Add(Singular(m.Value)); }
        return set;
    }

    /// <summary>True when every meaningful piece of the name is a word of the question.</summary>
    private static bool Hit(string name, HashSet<string> words)
    {
        var parts = Pieces(name).Where(p => !Noise.Contains(p)).ToList();
        return parts.Count > 0 && parts.All(p => words.Contains(p) || words.Contains(Singular(p)));
    }

    private static bool Touched(SoSide s, HashSet<string> words) =>
        Hit(s.EntityName, words) || s.Columns.Any(c => !string.Equals(c.Name, s.KeyColumn, StringComparison.OrdinalIgnoreCase) && !Pieces(c.Name).All(Generic.Contains) && Hit(c.Name, words));

    /// <summary>The link whose sides the question touches (two or more), and which sides.</summary>
    public static (SharedObjectLinkDbView Link, List<SoSide> Sides)? Pick(IEnumerable<SharedObjectLinkDbView> links, string question)
    {
        var words = Words(question);
        (SharedObjectLinkDbView Link, List<SoSide> Sides)? best = null;
        foreach (var l in links)
        {
            var touched = l.Sides.Where(s => Touched(s, words)).ToList();
            if (touched.Count >= 2 && (best == null || touched.Count > best.Value.Sides.Count)) best = (l, touched);
        }
        return best;
    }

    public sealed record SharedObjectLinkDbView(long Id, string Name, List<SoSide> Sides);

    // ---- the answer

    /// <summary>Markdown for the question, or null when no shared object is needed for it (the ordinary answer then goes on).</summary>
    public async Task<string?> AnswerAsync(ClaimsPrincipal user, string question, CancellationToken ct)
    {
        var rows = await _db.SharedObjectLinks.AsNoTracking().Where(l => l.CompanyId == _me.CompanyId).ToListAsync(ct);
        if (rows.Count == 0) return null;
        var views = rows.Select(l => new SharedObjectLinkDbView(l.Id, l.Name, SharedObjectService.SidesOf(l))).ToList();
        if (Pick(views, question) is not { } pick) return null;
        var (link, sides) = pick;

        // every product the answer needs must be one the asker can use: otherwise a plain refusal and no numbers at all
        var missing = new List<string>();
        foreach (var s in sides) if (!await _access.HasProductPermissionAsync(s.ProductId, "productAIChat", user, ct)) missing.Add(s.ProductName);
        if (missing.Count > 0)
            return $"**I can't answer this.** It needs {string.Join(" and ", missing.Select(m => $"the data product **{m}**"))}, which you can't use. " +
                   "No numbers from any product are shown. Ask an owner of that product for access.";

        var words = Words(question);
        var limit = _limits.MaxKeysPerSide;
        try
        {
            var parts = new List<Part>();
            foreach (var s in sides) parts.Add(await PlanAndRunAsync(s, words, limit, user, ct));
            return Render(link, parts, limit);
        }
        catch (SharedObjectException e) when (e.Status == 403)
        {
            // refused by that product's own rules (a table or column this person may not read): nothing is shown
            return $"**I can't answer this.** {e.Message} No numbers from any product are shown.";
        }
        catch (SharedObjectException e)
        {
            return $"**I couldn't answer this across {string.Join(" and ", sides.Select(s => s.ProductName))}.** {e.Message} Nothing was changed.";
        }
    }

    private sealed class Part
    {
        public SoSide Side = null!;
        public List<(string Label, string Kind)> Measures = new();
        public List<string> Filters = new();
        public Dictionary<string, decimal[]> Rows = new(StringComparer.Ordinal);
        public bool Truncated;
    }

    private async Task<Part> PlanAndRunAsync(SoSide stored, HashSet<string> words, int limit, ClaimsPrincipal user, CancellationToken ct)
    {
        // the columns as they are now: a link made before the ontology changed is refused, not guessed at
        var entity = (await _catalog.EntitiesAsync(stored.ProductId, ct)).FirstOrDefault(e => e.Id == stored.EntityId);
        var table = entity?.Tables.FirstOrDefault(t => t.FullName == stored.Table);
        if (table == null || !table.Columns.Any(c => string.Equals(c.Name, stored.KeyColumn, StringComparison.OrdinalIgnoreCase)))
            throw new SharedObjectException(409, $"The shared object is out of date: \"{stored.EntityName}\" or its key column \"{stored.KeyColumn}\" changed in {stored.ProductName}. An owner needs to link it again.");
        var side = stored with { Columns = table.Columns };
        var part = new Part { Side = side };
        var avg = words.Contains("average") || words.Contains("avg") || words.Contains("mean");
        var measures = side.Columns.Where(c => c.Numeric && !string.Equals(c.Name, side.KeyColumn, StringComparison.OrdinalIgnoreCase)
                                               && !Pieces(c.Name).All(Generic.Contains) && !c.Name.EndsWith("_id", StringComparison.OrdinalIgnoreCase) && Hit(c.Name, words)).ToList();
        var select = new StringBuilder($"{side.KeyColumn} AS k");
        var n = 0;
        foreach (var m in measures)
        {
            var fn = avg ? "AVG" : "SUM";
            select.Append($", {fn}({m.Name}) AS m{n++}");
            part.Measures.Add(($"{m.Name} ({(avg ? "average" : "total")})", fn));
        }
        if (measures.Count == 0) { select.Append($", COUNT(*) AS m{n}"); part.Measures.Add(($"{side.EntityName.ToLowerInvariant()} (count)", "COUNT")); }

        // filters: a value of a text column that the question names ("open" in the status column)
        var where = new StringBuilder($"{side.KeyColumn} IS NOT NULL");
        var textCols = side.Columns.Where(c => !c.Numeric && !string.Equals(c.Name, side.KeyColumn, StringComparison.OrdinalIgnoreCase) && !c.Name.EndsWith("_id", StringComparison.OrdinalIgnoreCase)
                                               && Regex.IsMatch(c.Type, "char|text|string", RegexOptions.IgnoreCase)).Take(4);
        foreach (var c in textCols)
        {
            var values = await _runner.RunAsync(side.ProductId, $"SELECT {c.Name} AS v FROM {side.Table} WHERE {c.Name} IS NOT NULL GROUP BY {c.Name} ORDER BY {c.Name}", 30, user, ct);
            var hit = values.Rows.Select(r => r[0]?.ToString() ?? "").Where(v => v.Length is > 0 and <= 40 && Regex.IsMatch(v, @"^[A-Za-z0-9 _\-]+$")
                                                                               && Pieces(v).All(p => words.Contains(p) || words.Contains(Singular(p)))).Distinct().ToList();
            if (hit.Count == 0) continue;
            where.Append($" AND {c.Name} IN ({string.Join(", ", hit.Select(v => $"'{v}'"))})");
            part.Filters.Add($"{c.Name} = {string.Join(" or ", hit)}");
        }

        var run = await _runner.RunAsync(side.ProductId, $"SELECT {select} FROM {side.Table} WHERE {where} GROUP BY {side.KeyColumn} ORDER BY {side.KeyColumn}", limit, user, ct);
        part.Truncated = run.Truncated;
        foreach (var r in run.Rows)
        {
            if (Norm(r[0]) is not { } key) continue;
            part.Rows[key] = r.Skip(1).Select(v => v == null ? 0m : Convert.ToDecimal(v, CultureInfo.InvariantCulture)).ToArray();
        }
        return part;
    }

    private static string Num(decimal d) => d.ToString("#,0.##", CultureInfo.InvariantCulture);

    private static string Render(SharedObjectLinkDbView link, List<Part> parts, int limit)
    {
        var matched = parts.Skip(1).Aggregate(new HashSet<string>(parts[0].Rows.Keys), (set, p) => { set.IntersectWith(p.Rows.Keys); return set; })
            .OrderBy(k => k, StringComparer.Ordinal).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"**Combined answer** · shared object **{link.Name}** · {string.Join(" + ", parts.Select(p => p.Side.ProductName))}");
        sb.AppendLine();
        var header = new List<string> { $"{link.Name} ({parts[0].Side.KeyColumn})" };
        foreach (var p in parts) header.AddRange(p.Measures.Select(m => $"{m.Label} — from {p.Side.ProductName}"));
        sb.AppendLine("| " + string.Join(" | ", header) + " |");
        sb.AppendLine("|" + string.Join("|", header.Select(_ => " --- ")) + "|");
        foreach (var k in matched.Take(ShownRows))
            sb.AppendLine("| " + string.Join(" | ", new[] { k }.Concat(parts.SelectMany(p => p.Rows[k].Select(Num)))) + " |");
        var totals = parts.SelectMany(p => Enumerable.Range(0, p.Measures.Count).Select(i => matched.Sum(k => p.Rows[k][i]))).ToList();
        sb.AppendLine("| **Total, " + matched.Count.ToString("N0", CultureInfo.InvariantCulture) + " matched** | " + string.Join(" | ", totals.Select(t => $"**{Num(t)}**")) + " |");
        if (matched.Count > ShownRows) sb.AppendLine().AppendLine($"Showing the first {ShownRows} of {matched.Count:N0} matched keys; the totals cover all of them.");
        sb.AppendLine();
        var unmatched = string.Join(", ", parts.Select(p => $"{p.Rows.Keys.Count(k => !matched.Contains(k)):N0} unmatched in {p.Side.ProductName}"));
        sb.AppendLine($"**{matched.Count:N0} keys matched**, {unmatched}.");
        foreach (var p in parts.Where(p => p.Filters.Count > 0)) sb.AppendLine($"Filter on {p.Side.ProductName}: {string.Join(", ", p.Filters)}.");
        foreach (var p in parts.Where(p => p.Truncated)) sb.AppendLine($"**Limit reached:** {p.Side.ProductName}: first {limit:N0} keys only, so matches beyond them are not counted.");
        sb.AppendLine();
        sb.AppendLine("Each product was asked as you, with your access. Only totals per key were combined; no table was copied.");
        return sb.ToString().TrimEnd();
    }
}
