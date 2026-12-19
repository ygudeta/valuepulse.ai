using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Services.Catalog;

/// <summary>
/// PulseIQ's answer to "what is the description / what are the tags / who owns table X?" in a chat about a data product,
/// built from what "Sync catalog details" stored for that table (not from a model's guess), marked "From source" with the
/// platform and sync date. Only tables in the chat's scope are candidates, and the caller's read check decides whether
/// anything is shown. A question that isn't about a table's catalog details, or a table with nothing synced, gets null
/// and goes the usual way.
/// </summary>
public static class SourceDetailsAnswer
{
    [Flags]
    public enum Wants { None = 0, Description = 1, Tags = 2, Owner = 4 }

    /// <summary>The result: <see cref="Denied"/> when the caller may not read the table (nothing about it is shown).</summary>
    public sealed record Result(string TableName, bool Denied, string Html);

    private static readonly Regex DescriptionAsk = new(@"\b(descriptions?|comments?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TagsAsk = new(@"\b(tags?|tagged|labels?|labelled|labeled)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex OwnerAsk = new(@"\b(owners?|owned|owns|ownership)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // asking about the details (not counting or grouping rows by a column called "tag" or "label")
    private static readonly Regex MetadataPhrase = new(
        @"\b(what|which|whats|what's|show|list|give|tell|get|any|its|the|table'?s?|who|where|are|is)\b[^?.!]{0,60}\b(descriptions?|comments?|tags?|tagged|labels?|labell?ed|owners?|owned|owns|ownership)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex DataAsk = new(
        @"\b(sum|total|average|avg|count|how many|how much|top \d+|trend|per|group(ed)? by|broken down|revenue of|chart|plot|forecast|compare)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>What the question asks for (None when it isn't a question about catalog details).</summary>
    public static Wants Asks(string? message)
    {
        var m = message ?? "";
        if (m.Length == 0 || m.Length > 400 || !MetadataPhrase.IsMatch(m) || DataAsk.IsMatch(m)) return Wants.None;
        var w = Wants.None;
        if (DescriptionAsk.IsMatch(m)) w |= Wants.Description;
        if (TagsAsk.IsMatch(m)) w |= Wants.Tags;
        if (OwnerAsk.IsMatch(m)) w |= Wants.Owner;
        return w;
    }

    /// <summary>
    /// The one table in scope the question names (by name or full name, as a whole word); with a single table in scope,
    /// "the table" / "this table" / "it" names it. Null when no table, or more than one, matches.
    /// </summary>
    public static TableEmbeddingDto? NamedTable(string? message, IReadOnlyList<TableEmbeddingDto>? scoped)
    {
        var m = message ?? "";
        var tables = (scoped ?? Array.Empty<TableEmbeddingDto>()).Where(t => t?.TableVertex != null && !string.IsNullOrWhiteSpace(t.TableVertex.Key)).ToList();
        bool Named(string? name) => !string.IsNullOrWhiteSpace(name)
            && Regex.IsMatch(m, @"(?<![\w.])" + Regex.Escape(name!) + @"(?![\w])", RegexOptions.IgnoreCase);
        var hits = tables.Where(t => Named(t.TableVertex.FullName) || Named(t.TableVertex.Name)).GroupBy(t => t.TableVertex.Key).Select(g => g.First()).ToList();
        if (hits.Count == 1) return hits[0];
        if (hits.Count == 0 && tables.Select(t => t.TableVertex.Key).Distinct().Count() == 1 && Regex.IsMatch(m, @"\b(the|this|that) table\b|\bits\b", RegexOptions.IgnoreCase))
            return tables[0];
        return null;
    }

    public static string PlatformLabel(string? platform) => (platform ?? "").ToLowerInvariant() switch
    {
        "databricks" => "Databricks",
        "snowflake" => "Snowflake",
        "bigquery" => "BigQuery",
        var p => string.IsNullOrWhiteSpace(p) ? "the source" : p,
    };

    /// <summary>
    /// The read rule for a table's catalog details in a product chat: the chat's data product lets the caller read its
    /// details (productDetailsRead), or the table itself does (repositoryDetailsRead, the same rule as the asset page).
    /// </summary>
    public static Func<string, CancellationToken, Task<bool>> ReadCheck(IResourceAccessEvaluator access, ITableAccessGuard tables, long? productId, ClaimsPrincipal user) =>
        async (key, ct) => (productId is > 0 && await access.HasProductPermissionAsync(productId.Value, "productDetailsRead", user, ct))
                           || await tables.DenyReasonAsync(key, "repositoryDetailsRead", user, ct) == null;

    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "").Replace("&#39;", "'").Replace("&quot;", "\"");

    /// <summary>
    /// The answer for a question about a table's catalog details, or null when the question isn't one, names no single
    /// table in scope, or the table has nothing synced. <paramref name="mayRead"/> is the caller's existing read check on
    /// the table (through the chat's data product or the table itself); when it says no, the result is a refusal that
    /// shows none of the table's details.
    /// </summary>
    public static async Task<Result?> TryAnswerAsync(AppDbContext db, long companyId, string? message, IReadOnlyList<TableEmbeddingDto>? scoped,
        Func<string, CancellationToken, Task<bool>> mayRead, CancellationToken ct = default)
    {
        var wants = Asks(message);
        if (wants == Wants.None || companyId <= 0) return null;
        var table = NamedTable(message, scoped);
        if (table == null) return null;
        var key = table.TableVertex.Key;
        var name = string.IsNullOrWhiteSpace(table.TableVertex.Name) ? key : table.TableVertex.Name;

        var rows = await db.SourceDetails.AsNoTracking()
            .Where(d => d.CompanyId == companyId && d.TableKey == key && d.ColumnKey == "" && d.RemovedAt == null && (d.Kind == "description" || d.Kind == "tag" || d.Kind == "owner"))
            .ToListAsync(ct);
        if (rows.Count == 0) return null;

        // the check comes before anything about the table is put in the answer
        if (!await mayRead(key, ct))
            return new Result(name, true, "<p>You don't have access to the details of that table. Ask its owner for access to a data product built on it.</p>");

        var desc = rows.FirstOrDefault(d => d.Kind == "description");
        var tags = rows.Where(d => d.Kind == "tag").OrderBy(d => d.Name).ThenBy(d => d.Value).Select(d => d.Value == "" ? d.Name : $"{d.Name}={d.Value}").Distinct().ToList();
        var owners = rows.Where(d => d.Kind == "owner").Select(d => d.Value).Where(v => !string.IsNullOrWhiteSpace(v)).Distinct().ToList();
        var shown = rows.Where(d => d.Kind is "description" or "tag" || (wants.HasFlag(Wants.Owner) && d.Kind == "owner")).ToList();
        if (shown.Count == 0) shown = rows;
        var latest = shown.OrderByDescending(d => d.SyncedAt).First();
        var platform = PlatformLabel(latest.Platform);
        var marker = $"From source ({platform}, synced {latest.SyncedAt:yyyy-MM-dd})";

        var sb = new StringBuilder();
        sb.Append($"<p>What the {H(platform)} catalog says about <b>{H(table.TableVertex.FullName ?? name)}</b>, brought in by Sync catalog details. <i>{H(marker)}</i>.</p><ul>");
        sb.Append(desc != null
            ? $"<li><b>Description</b> ({H(marker)}): {H(desc.Value)}</li>"
            : "<li><b>Description</b>: the source has no description for this table.</li>");
        sb.Append(tags.Count > 0
            ? $"<li><b>Tags</b> ({H(marker)}): {H(string.Join(", ", tags))}</li>"
            : "<li><b>Tags</b>: the source has no tags on this table.</li>");
        if (wants.HasFlag(Wants.Owner))
            sb.Append(owners.Count > 0
                ? $"<li><b>Owner</b> ({H(marker)}): {H(string.Join(", ", owners))}</li>"
                : "<li><b>Owner</b>: the source names no owner for this table.</li>");
        sb.Append("</ul>");
        // a person's own text on the catalog page stays; say so when it differs from the source's
        var page = table.TableVertex.Summary;
        if (desc != null && !string.IsNullOrWhiteSpace(page) && !string.Equals(page.Trim(), desc.Value.Trim(), StringComparison.Ordinal)
            && !string.Equals(page, desc.AppliedText, StringComparison.Ordinal))
            sb.Append($"<p>The table's catalog page shows a description a person wrote, which is kept: {H(page)}</p>");
        sb.Append($"<p>These come from the warehouse catalog ({H(platform)}) and are marked From source on the table's catalog page.</p>");
        return new Result(name, false, sb.ToString());
    }
}
