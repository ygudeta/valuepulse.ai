using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Dashboard;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Repository;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>
/// How a PulseIQ answer was reached, for the reader: the product it was asked against, which of its assets the SQL
/// read (the others shown greyed), the business concepts matched in the question, and the reasoning stages in the
/// shape PulseBI's build trace uses: the data, the business definitions applied, the ontology, the result.
/// </summary>
public sealed class ChatAnswerContextService
{
    private readonly AppDbContext _db;
    private readonly DashboardBusinessContextService _business;
    private readonly ILogger<ChatAnswerContextService> _logger;
    private readonly ValuePulse.Backend.Repository.Graph.ArangoGraphService _arango;
    private readonly AnswerCheckRegistry _checks;

    public ChatAnswerContextService(AppDbContext db, DashboardBusinessContextService business, ILogger<ChatAnswerContextService> logger,
        ValuePulse.Backend.Repository.Graph.ArangoGraphService arango)
    {
        _checks = AnswerCheckRegistry.Shared;
        _arango = arango;
        _db = db;
        _business = business;
        _logger = logger;
    }

    private static string Key(string? id) => DashboardBusinessKnowledge.Key(id);

    /// <param name="sqlTables">Table names the executed SQL reads (as the SQL parser returns them).</param>
    public async Task<AnswerContext?> BuildAsync(OrchestrationContext context, IReadOnlyCollection<string> sqlTables, string? sql)
    {
        var productId = ProductIdOf(context);
        if (productId == null) return null;
        var product = await _db.Products.AsNoTracking().Where(p => p.Id == productId)
            .Select(p => new { p.Id, p.Name, p.Kit, p.Assets, p.RepositoryId }).FirstOrDefaultAsync();
        if (product == null) return null;

        // ---- the product's assets, and which the SQL read ----
        var assetIds = string.Equals(product.Kit, "360", StringComparison.OrdinalIgnoreCase) ? product.Assets ?? new List<long>() : new List<long> { product.Id };
        var assets = await _db.Products.AsNoTracking().Where(p => assetIds.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.RepositoryId }).ToListAsync();
        var tableByKey = (context.ScopedMetadata ?? new())
            .Where(t => t.TableVertex?.Key != null)
            .GroupBy(t => t.TableVertex.Key)
            .ToDictionary(g => g.Key, g => g.First().TableVertex.Name ?? g.Key, StringComparer.OrdinalIgnoreCase);
        // a research step runs on its own copy of the context, so its tables may not be in the scoped metadata:
        // the product's own tables are looked up too, so whatever the SQL read is recognised
        foreach (var a in assets)
        {
            var key = Key(a.RepositoryId);
            if (key.Length == 0 || tableByKey.ContainsKey(key)) continue;
            try
            {
                var t = await _arango.GetVertexByKeyAsync<ValuePulse.Backend.Models.Graph.TableVertex>("Table", key);
                if (!string.IsNullOrWhiteSpace(t?.Name)) tableByKey[key] = t.Name;
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Table {Key} not found for the answer context", key); }
        }
        var read = new HashSet<string>(sqlTables.Select(Last), StringComparer.OrdinalIgnoreCase);
        var usedKeys = tableByKey.Where(t => read.Contains(Last(t.Value))).Select(t => t.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);

        // ---- business knowledge, loaded the way PulseBI loads it (Sources drives which products it reads) ----
        DashboardBusinessKnowledge? k = null;
        var sources = context.Sources;
        try
        {
            context.Sources = new List<SourceRequest> { new() { From = "product", Entity = product.Id.ToString() } };
            k = await _business.LoadAsync(context);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Business context for the answer could not be loaded."); }
        finally { context.Sources = sources; }

        var answer = new AnswerContext
        {
            Question = context.Message,
            ProductId = product.Id,
            ProductName = product.Name,
            OntologyProductId = k?.OntologyProductId,
            Concepts = context.ResolvedConceptLabels?.ToList() ?? new List<string>(),
            Basis = context.AnswerBasis is { } b && !string.IsNullOrWhiteSpace(b.Metric)
                ? new AnswerBasisDto
                {
                    Metric = b.Metric,
                    Measure = b.Measure,
                    Entity = string.IsNullOrWhiteSpace(b.Entity) ? null : b.Entity,
                    Assumptions = b.Assumptions?.Where(a => !string.IsNullOrWhiteSpace(a)).Take(5).ToList() ?? new List<string>(),
                    AppearsWhen = string.IsNullOrWhiteSpace(b.AppearsWhen) ? null : b.AppearsWhen,
                    Figures = b.Figures is { } f ? new AnswerFiguresDto
                    {
                        Measure = f.Measure, Format = f.Format, Rows = f.Rows, Total = f.Total, Average = f.Average,
                        Min = f.Min, Max = f.Max, MinLabel = f.MinLabel, MaxLabel = f.MaxLabel, Top5Share = f.Top5Share, Definition = f.Definition, TopN = f.TopN, RowsLabel = f.RowsLabel, HideRows = f.HideRows,
                    } : null,
                    Shown = b.Shown,
                    Total = b.Total,
                    Truncated = b.Truncated,
                }
                : null,
        };

        // entity names per table (from the ontology), so an asset reads "Flight" next to its table
        var entityByTable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in k?.Ontology?.Entities ?? new())
            foreach (var t in e.MappedTableIds ?? new())
                entityByTable.TryAdd(Key(t), e.Name);

        answer.Assets = assets
            .Select(a =>
            {
                var key = Key(a.RepositoryId);
                return new AnswerAsset
                {
                    Id = a.Id,
                    Name = Regex.Replace(a.Name ?? "", @"\s+Product$", ""),
                    TableKey = key.Length > 0 ? key : null,
                    Table = tableByKey.TryGetValue(key, out var n) ? n : null,
                    Entity = entityByTable.TryGetValue(key, out var en) ? en : null,
                    Used = key.Length > 0 && usedKeys.Contains(key),
                };
            })
            .OrderByDescending(a => a.Used).ThenBy(a => a.Name)
            .ToList();

        // ---- stages (PulseBI trace shape) ----
        var data = DashboardTraceBuilder.Data(k, usedKeys, assets.Count, context.Datasets);
        data.Summary = usedKeys.Count == 0
            ? "Couldn't tell which tables the query read"
            : $"Read {usedKeys.Count} of {assets.Count} datasets: " + string.Join(", ", answer.Assets.Where(a => a.Used).Select(a => a.Entity ?? a.Name));
        answer.Stages.Add(new AnswerStage { Title = "Found the right data", Stage = data });

        var definitions = Definitions(sql, k, context, usedKeys);
        if (definitions != null) answer.Stages.Add(new AnswerStage { Title = "Applied your business definitions", Stage = definitions });

        // every column of the tables read, from the metadata graph itself: the session's metadata may be a subset
        var columns = new List<TableColumns>();
        try { columns = await ColumnsOfAsync(_arango, usedKeys); }
        catch (Exception ex) { _logger.LogWarning(ex, "Columns for the answer's provenance could not be read; its query is withheld."); }

        try { answer.Provenance = BuildProvenance(answer, sql, k, context, usedKeys, definitions, columns); }
        catch (Exception ex) { _logger.LogInformation(ex, "Provenance for the answer could not be built"); }

        // "PulseIQ checks its own numbers": the SQL stays here, the browser gets an id to ask for the checks by. Only an
        // answer whose query the reader may see (not withheld for an owner-only table or a protected column) is checkable.
        if (!string.IsNullOrWhiteSpace(answer.Provenance?.Sql) && !string.IsNullOrWhiteSpace(sql) && context.Connection != null && context.UserId is long checkUser)
            answer.CheckId = _checks.Register(new AnswerCheckEntry
            {
                Sql = sql, CompanyId = context.TenantId, UserId = checkUser, ProductId = product.Id,
                ConnectionId = context.Connection.Id, Platform = context.Connection.PlatformName,
                ThreadId = context.ThreadId, SessionId = context.SessionId,
            });

        var model = DashboardTraceBuilder.Model(k, usedKeys, context.Datasets);
        if (model != null)
        {
            var used = model.Entities.Where(e => e.Used).Select(e => e.Name).ToList();
            var linked = model.Entities.Where(e => !e.Used).Select(e => e.Name).Take(4).ToList();
            model.Summary = used.Count == 0
                ? "The answer doesn't map to an ontology entity"
                : $"Uses {Join(used)}" + (linked.Count > 0 ? $" · linked to {Join(linked)}" : "");
            answer.Stages.Add(new AnswerStage
            {
                Title = string.IsNullOrWhiteSpace(model.ProductName) ? "Mapped to your ontology" : $"Mapped to your {model.ProductName} ontology",
                Stage = model,
            });
        }

        answer.Stages.Add(new AnswerStage
        {
            Title = "Answered your question",
            Stage = new TraceResults
            {
                Stage = "results",
                // the one line a collapsed trace shows: how the answer was produced (the title already says what)
                Summary = $"Read {usedKeys.Count} of {assets.Count} datasets"
                          + (definitions == null ? "" : definitions.Metrics.Any(m => m.Kind == "business") ? " · your business definitions"
                              : definitions.Metrics.Any(m => m.Kind == "semantic") ? " · semantic layer, not certified" : " · composed by AI")
                          + (model?.ProductName is { Length: > 0 } pn ? $" · {pn} ontology" : ""),
            },
        });
        if (context.CertifiedOnly) answer.Certified = await CertifiedInfoAsync(context, product.Id, answer, definitions, k, sql);
        return answer;
    }

    /// <summary>
    /// "Certified sources only": which certified products, glossary terms and metrics the answer used. When it used a metric
    /// that isn't certified (semantic layer only, or composed by AI) or an asset that isn't, the info says Refused with why,
    /// and the caller replaces the answer with the plain refusal. Anything that can't be read counts as uncertified.
    /// </summary>
    private async Task<CertifiedSourcesInfo> CertifiedInfoAsync(OrchestrationContext context, long productId, AnswerContext answer,
        TraceDefinitions? definitions, DashboardBusinessKnowledge? k, string? sql)
    {
        var info = new CertifiedSourcesInfo();
        // the tables the executed SQL reads, from the SQL itself: the answer's asset list only names what it recognised,
        // so a table it missed (another product's, or one it couldn't match) must not slip through
        var read = AnswerProvenanceBuilder.TablesRead(sql);
        var readSet = (read ?? new List<string>()).Select(Last).Where(n => n.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var ids = answer.Assets.Select(a => a.Id).Append(productId).Distinct().ToList();
        var all = await _db.Products.AsNoTracking().Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.Status, p.CertificationJson, p.GlossaryGovernanceJson }).ToListAsync();
        string Clean(string? n) => Regex.Replace(n ?? "", @"\s+Product$", "");
        bool IsCertified(long id) => all.Any(r => r.Id == id
            && CertifiedSourcesPolicy.IsCertifiedProduct(r.Status, CertifiedSourcesPolicy.CertificationStatusOf(r.CertificationJson)));

        // what the answer drew on: the chat's product, the assets marked used, and every asset whose table the SQL reads
        var relevant = answer.Assets.Where(a => a.Used || (!string.IsNullOrWhiteSpace(a.Table) && readSet.Contains(Last(a.Table!))))
            .Select(a => a.Id).Append(productId).ToHashSet();
        var rows = all.Where(r => relevant.Contains(r.Id)).ToList();
        var uncertified = rows.Where(r => !IsCertified(r.Id)).ToList();
        info.Products = rows.Except(uncertified).Select(r => Clean(r.Name)).ToList();
        // every table the SQL reads must be a table of a certified asset of this product
        var certifiedTables = answer.Assets.Where(a => IsCertified(a.Id) && !string.IsNullOrWhiteSpace(a.Table))
            .Select(a => Last(a.Table!)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var outside = readSet.Where(t => !certifiedTables.Contains(t)).ToList();
        // the tables a certified formula may come from: a certified asset of this product whose table the SQL reads.
        // A KPI or glossary metric certified for another product's table, or with no table at all, never counts
        var scopedKeys = answer.Assets.Where(a => IsCertified(a.Id) && a.TableKey != null && !string.IsNullOrWhiteSpace(a.Table)
                && readSet.Contains(Last(a.Table!)))
            .Select(a => Key(a.TableKey)).Where(t => t.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool InScope(string? tableId) => !string.IsNullOrWhiteSpace(tableId) && scopedKeys.Contains(Key(tableId));
        var scopedKpis = (k?.SavedKpis ?? new()).Where(x => x.Certified && InScope(x.TableId)).ToList();
        // the glossary's sign-off belongs to the chat's own certified product (not to any asset that happens to have one):
        // an unsigned or stale glossary never certifies a term, whatever else is attached
        var glossaryCertified = rows.Any(r => r.Id == productId && !uncertified.Contains(r)
            && CertifiedSourcesPolicy.IsCertifiedGlossaryJson(r.GlossaryGovernanceJson));

        var certifiedKpis = scopedKpis.Select(x => Normalize(x.Expression)).Where(x => x.Length > 0).ToHashSet();
        var semanticSource = (context.SemanticViews ?? new()).SelectMany(v => v.Measures ?? new())
            .Where(m => !string.IsNullOrWhiteSpace(m.Expression))
            .GroupBy(m => Normalize(m.Expression)).ToDictionary(g => g.Key, g => g.First().BusinessSource);
        var bad = new List<string>();
        foreach (var m in definitions?.Metrics ?? new())
        {
            var f = Normalize(m.Formula);
            semanticSource.TryGetValue(f, out var businessSource);
            var viaKpi = certifiedKpis.Contains(f);
            var viaGlossary = m.Kind == "business" && glossaryCertified && (m.Source ?? "").Contains("glossary", StringComparison.OrdinalIgnoreCase);
            if (CertifiedSourcesPolicy.IsCertifiedMetric(m.Kind, viaKpi || viaGlossary, businessSource))
            {
                (viaGlossary && !viaKpi ? info.GlossaryTerms : info.Metrics).Add(m.Name);
                continue;
            }
            bad.Add($"{m.Name} ({(m.Kind == "semantic" ? "semantic layer, not certified" : m.Kind == "composed" ? "composed by AI" : "not certified")})");
        }
        if (uncertified.Count > 0 || !all.Any(r => r.Id == productId))
        {
            info.Refused = true;
            info.NotUsed = uncertified.Select(r => Clean(r.Name)).ToList();
            info.Reason = "Part of the data it needs isn't certified.";
        }
        else if (read == null || readSet.Count == 0)
        {
            info.Refused = true;
            info.Reason = "Which data it read couldn't be told, so it is treated as not certified.";
        }
        else if (outside.Count > 0)
        {
            info.Refused = true;
            info.Reason = "Part of the data it needs isn't in a certified data product.";
        }
        else if (bad.Count > 0)
        {
            info.Refused = true;
            info.Reason = $"It would need {string.Join(", ", bad.Take(3))}, and only certified metrics are used.";
        }
        else
        {
            // the definitions above only name what they recognise: everything the query computes must be certified too
            // only formulas certified for the tables it reads: one certified for another product's data is not certified here
            var formulas = scopedKpis.Select(x => x.Expression)
                .Concat((context.SemanticViews ?? new()).Where(v => InScope(v.TableId)).SelectMany(v => v.Measures ?? new())
                    .Where(m => CertifiedSourcesPolicy.IsCertifiedMetric("semantic", false, m.BusinessSource)).Select(m => m.Expression))
                .Concat((k?.Metrics ?? new()).Where(b => glossaryCertified && (b.Source ?? "").Contains("glossary", StringComparison.OrdinalIgnoreCase)
                    && InScope(b.TableKey)).Select(b => b.Formula));
            if (!CertifiedSqlCheck.ComputesOnlyCertified(sql, formulas))
            {
                info.Refused = true;
                info.Reason = "It would need a calculation that isn't a certified metric.";
            }
        }
        if (info.Refused) { info.Products.Clear(); info.GlossaryTerms.Clear(); info.Metrics.Clear(); }
        return info;
    }

    /// <summary>A table as the metadata graph holds it: how many columns it has, and which of them are protected.</summary>
    public sealed record TableColumns(string Key, string Name, int Columns, List<string> Protected);

    /// <summary>Protected: anything above "internal" (confidential, restricted), or personal data.</summary>
    public static async Task<List<TableColumns>> ColumnsOfAsync(ValuePulse.Backend.Repository.Graph.ArangoGraphService graph, IReadOnlyCollection<string> tableKeys)
    {
        if (tableKeys.Count == 0) return new();
        return await graph.QueryAsync<TableColumns>(@"
            FOR k IN @keys
                LET t = DOCUMENT(CONCAT('Table/', k))
                FILTER t != null
                LET cols = (FOR c IN 1..1 OUTBOUND t HasColumn RETURN c)
                LET hidden = (
                    FOR c IN cols
                        LET cl = c.classification || c.Classification || {}
                        FILTER c.isPII == true OR c.IsPII == true
                            OR c.semanticProfile.isPII == true OR c.SemanticProfile.IsPII == true
                            OR LOWER(cl.sensitivity || cl.Sensitivity || '') NOT IN ['', 'public', 'internal']
                            OR LOWER(c.sensitivity || c.Sensitivity || '') NOT IN ['', 'public', 'internal']
                        RETURN c.name || c.Name)
                RETURN { Key: k, Name: t.name || t.Name, Columns: LENGTH(cols), Protected: hidden }",
            new Dictionary<string, object> { { "keys", tableKeys.ToList() } });
    }

    /// <summary>
    /// What the number popover shows, from what the answer already holds. Access: only tables the SQL read and the reader
    /// may see are named (owner-only entities' tables are left out), and a condition on a restricted column is not listed.
    /// <paramref name="columns"/> is the graph's full column list of the tables read: when one of the SQL's tables has
    /// none there, or the SQL's tables can't be told, the query's text, conditions and formulas are withheld.
    /// Null (no popover at all) when the answer read an owner-only table: any detail could say something about it.
    /// </summary>
    public static AnswerProvenanceDto? BuildProvenance(AnswerContext answer, string? sql, DashboardBusinessKnowledge? k,
        OrchestrationContext context, HashSet<string> usedKeys, TraceDefinitions? definitions, IReadOnlyCollection<TableColumns>? columns = null)
    {
        var ownersOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in k?.Ontology?.Entities ?? new())
            if (string.Equals(e.Access, "owners", StringComparison.OrdinalIgnoreCase))
                foreach (var t in e.MappedTableIds ?? new()) ownersOnly.Add(Key(t));
        if (usedKeys.Any(key => ownersOnly.Contains(Key(key))) || answer.Assets.Any(a => a.Used && a.TableKey != null && ownersOnly.Contains(a.TableKey)))
            return null;
        var tables = answer.Assets.Where(a => a.Used && (a.TableKey == null || !ownersOnly.Contains(a.TableKey)))
            .Select(a => a.Table ?? a.Name).ToList();

        var hiddenTables = answer.Assets.Where(a => a.Used && a.TableKey != null && ownersOnly.Contains(a.TableKey))
            .SelectMany(a => new[] { a.Table, a.Name }).Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).ToList();
        // the SQL may read a table of the session that is not one of this product's assets (a second source)
        var assetKeys = answer.Assets.Select(a => a.TableKey).Where(key => key != null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var t in context.ScopedMetadata ?? new())
            if (t.TableVertex?.Key is { } key && usedKeys.Contains(key) && !assetKeys.Contains(key) && !string.IsNullOrWhiteSpace(t.TableVertex.Name))
                (ownersOnly.Contains(key) ? hiddenTables : tables).Add(t.TableVertex.Name);

        var metrics = (definitions?.Metrics ?? new()).Select(m => new ProvenanceMetricDto
        {
            Name = m.Name ?? "",
            Kind = m.Kind ?? "composed",
            Formula = m.Formula,
            Meaning = m.Meaning,
            // the state of the saved KPI of that name, as stored; no KPI record, no certification line
            Certification = m.Kind == "business" && k?.SavedKpis.FirstOrDefault(s => string.Equals(s.Title, m.Name, StringComparison.OrdinalIgnoreCase)) is { } kpi
                ? (kpi.Certified ? "Certified" : "Not certified")
                : null,
        }).ToList();

        // Columns the reader may not see: only of tables this SQL names (an unrelated table's column does not hide this
        // answer's SQL), and anything above "internal": confidential, restricted, or flagged as personal data.
        bool Protected(string? s) => !string.IsNullOrWhiteSpace(s)
            && !string.Equals(s, "public", StringComparison.OrdinalIgnoreCase) && !string.Equals(s, "internal", StringComparison.OrdinalIgnoreCase);
        bool NamedInSql(string? table) => string.IsNullOrWhiteSpace(sql) || string.IsNullOrWhiteSpace(table)
            || Regex.IsMatch(sql, @"(?<![A-Za-z0-9_])" + Regex.Escape(table) + @"(?![A-Za-z0-9_])", RegexOptions.IgnoreCase);
        var hidden = (context.ScopedMetadata ?? new())
            .Where(t => t.TableVertex?.Key != null && usedKeys.Contains(t.TableVertex.Key) && NamedInSql(t.TableVertex.Name))
            .SelectMany(t => t.ColumnVertices ?? new())
            .Where(c => Protected(c.Classification?.Sensitivity) || Protected(c.Sensitivity) || c.SemanticProfile?.IsPII == true)
            .Select(c => c.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        hidden.AddRange((columns ?? Array.Empty<TableColumns>()).Where(t => NamedInSql(t.Name))
            .SelectMany(t => t.Protected ?? new()).Where(n => !string.IsNullOrWhiteSpace(n)));
        var unknownColumns = false;
        if (columns != null && !string.IsNullOrWhiteSpace(sql))
        {
            var known = columns.Where(t => t.Columns > 0).Select(t => Last(t.Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var reads = AnswerProvenanceBuilder.TablesRead(sql);
            unknownColumns = reads == null || reads.Any(n => !known.Contains(n));
        }
        // key attributes the ontology marks owner-only are hidden columns too (as the ontology explorer treats them);
        // fail closed: hidden for every reader of the popover
        foreach (var e in k?.Ontology?.Entities ?? new())
        {
            var mapped = (e.MappedTableIds ?? new()).Select(Key).ToList();
            if (!mapped.Any(usedKeys.Contains)) continue;
            var cols = (context.ScopedMetadata ?? new()).Where(t => t.TableVertex?.Key != null && mapped.Contains(t.TableVertex.Key, StringComparer.OrdinalIgnoreCase))
                .SelectMany(t => t.ColumnVertices ?? new()).ToList();
            foreach (var a in e.KeyAttributes ?? new())
                if (string.Equals(a.Access, "owners", StringComparison.OrdinalIgnoreCase))
                {
                    var col = a.Column ?? cols.FirstOrDefault(c => string.Equals(c.Name, a.Name, StringComparison.OrdinalIgnoreCase))?.Name;
                    if (!string.IsNullOrWhiteSpace(col)) hidden.Add(col);
                }
        }

        var f = context.AnswerBasis?.Figures;
        // measure columns: the answer's own figures name them; otherwise the numeric columns of the result itself
        var measureColumns = (f?.Columns is { Count: > 0 } ? f.Columns : context.ResultMeasureColumns)
            .Where(c => !hidden.Contains(c, StringComparer.OrdinalIgnoreCase)).ToList();
        // a KPI answer (the result is one row with one number): that number and "1 row" come from the result itself, ahead of
        // the key figures, which describe longer results
        // A table's key: the column flagged as primary key, or (the metadata often carries no flag) the one named "id" or
        // "<table>_id", the usual name of a table's own identifier. A count of it over one table counts that table's rows.
        var primaryKeys = (context.ScopedMetadata ?? new())
            .Where(t => t.TableVertex?.Key != null && usedKeys.Contains(t.TableVertex.Key) && NamedInSql(t.TableVertex.Name))
            .SelectMany(t => (t.ColumnVertices ?? new()).Where(c => c.IsPrimaryKey
                || string.Equals(c.Name, "id", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Name, (t.TableVertex!.Name ?? "") + "_id", StringComparison.OrdinalIgnoreCase)))
            .Select(c => c.Name).ToList();
        var kpi = context.ResultRows == 1 && context.ResultSingleValue != null;
        var provenance = AnswerProvenanceBuilder.Build(sql, answer.ProductName, tables, metrics,
            kpi ? 1 : f?.Rows ?? context.AnswerBasis?.Shown ?? context.ResultRows ?? (context.ResultSingleValue != null ? 1 : null),
            kpi ? context.ResultSingleValue : f?.Total ?? context.AnswerBasis?.SingleValue ?? context.ResultSingleValue, hidden, measureColumns, hiddenTables, primaryKeys, unknownColumns);
        // every cell of the result's measure columns, so a figure in the summary text can be matched to its column and row;
        // none when the reader may not see one of the result's measure columns
        if (!context.ResultMeasureColumns.Any(c => hidden.Contains(c, StringComparer.OrdinalIgnoreCase)))
            provenance.MeasureCells = context.VisibleCells(hidden);
        return provenance;
    }

    /// <summary>The product the chat is about: the dataset sources carry it ("product", id).</summary>
    private static long? ProductIdOf(OrchestrationContext context)
    {
        foreach (var s in context.Sources ?? new())
            if (string.Equals(s?.From, "product", StringComparison.OrdinalIgnoreCase) && long.TryParse(s.Entity?.ToString(), out var id)) return id;
        foreach (var d in context.Datasets ?? new())
        {
            if (d?.Source == null) continue;
            var from = d.Source.TryGetValue("from", out var f) ? f?.ToString() : null;
            var entity = d.Source.TryGetValue("entity", out var e) ? e?.ToString() : null;
            if (string.Equals(from, "product", StringComparison.OrdinalIgnoreCase) && long.TryParse(entity, out var id)) return id;
        }
        return null;
    }

    /// <summary>
    /// The measures the SQL computes: a business metric or semantic measure when its formula appears in the SQL,
    /// otherwise an aggregate composed by the AI for this answer.
    /// </summary>
    private static TraceDefinitions? Definitions(string? sql, DashboardBusinessKnowledge? k, OrchestrationContext context, HashSet<string> usedKeys)
    {
        if (string.IsNullOrWhiteSpace(sql)) return null;
        var normalizedSql = Normalize(sql);
        var metrics = new List<TraceMetric>();
        var covered = new List<string>();

        string TableName(string? key) => context.Datasets?.FirstOrDefault(d => Key(d.Id) == Key(key))?.Name is { } n
            ? Regex.Replace(n, @"\s+Product$", "")
            : Key(key);

        foreach (var bm in (k?.Metrics ?? new()).Where(b => b.TableKey == null || usedKeys.Contains(Key(b.TableKey))))
        {
            var f = Normalize(bm.Formula);
            if (f.Length < 6 || !normalizedSql.Contains(f)) continue;
            covered.Add(f);
            metrics.Add(new TraceMetric { Name = bm.Name, Kind = "business", Source = bm.Source, Meaning = bm.Meaning, Formula = bm.Formula, Table = TableName(bm.TableKey) });
        }
        // only measures of the tables the query read: the same formula (SUM(revenue)) exists on several tables
        foreach (var view in (context.SemanticViews ?? new()).Where(v => usedKeys.Contains(Key(v.TableId))))
            foreach (var m in view.Measures ?? new())
            {
                var f = Normalize(m.Expression);
                if (f.Length < 6 || !normalizedSql.Contains(f) || covered.Contains(f)) continue;
                covered.Add(f);
                metrics.Add(new TraceMetric { Name = string.IsNullOrWhiteSpace(m.Label) ? m.Name : m.Label, Kind = "semantic", Source = "the semantic layer", Meaning = m.Description, Formula = m.Expression, Table = TableName(view.TableId) });
            }
        foreach (var (expr, alias) in Aggregates(sql))
        {
            var f = Normalize(expr);
            if (covered.Any(c => c.Contains(f) || f.Contains(c))) continue;
            covered.Add(f);
            metrics.Add(new TraceMetric { Name = alias ?? expr, Kind = "composed", Source = "AI, for this answer only", Formula = expr });
        }
        if (metrics.Count == 0) return null;

        var rules = new List<TraceRule>();
        foreach (var t in usedKeys)
            if (k?.TableGlossaries.TryGetValue(t, out var g) == true)
                rules.AddRange(g.Glossary.Rules.Take(3).Select(r => new TraceRule { Table = TableName(t), Text = DashboardBusinessKnowledge.Trim(r.Replace("`", ""), 200) }));

        var business = metrics.Count(m => m.Kind == "business");
        var composed = metrics.Count(m => m.Kind == "composed");
        return new TraceDefinitions
        {
            Stage = "definitions",
            Summary = DefinitionsSummary(metrics),
            Metrics = metrics.OrderBy(m => m.Kind == "business" ? 0 : m.Kind == "semantic" ? 1 : 2).ToList(),
            Rules = rules.Take(12).ToList(),
        };
    }

    /// <summary>"Revenue · from your business definitions" / "Revenue (semantic layer), Load factor (composed by AI)".</summary>
    private static string DefinitionsSummary(List<TraceMetric> metrics)
    {
        static string Where(string kind) => kind == "business" ? "your business definitions" : kind == "semantic" ? "the semantic layer, not yet certified" : "composed by AI for this answer";
        var groups = metrics.GroupBy(m => m.Kind).OrderBy(g => g.Key == "business" ? 0 : g.Key == "semantic" ? 1 : 2).ToList();
        if (groups.Count == 1)
            return $"{Join(groups[0].Select(m => m.Name).Take(4).ToList())} · {(groups[0].Key == "composed" ? "" : "from ")}{Where(groups[0].Key)}";
        return string.Join("; ", groups.Select(g => $"{Join(g.Select(m => m.Name).Take(3).ToList())} ({(g.Key == "business" ? "business definition" : g.Key == "semantic" ? "semantic layer, not certified" : "composed by AI")})"));
    }

    /// <summary>Top-level aggregate expressions in the SELECT lists (SUM(...), COUNT(...), ...) with their aliases.</summary>
    public static List<(string Expr, string? Alias)> Aggregates(string sql)
    {
        var found = new List<(string, string?)>();
        foreach (Match m in Regex.Matches(sql, @"\b(SUM|COUNT|AVG|MIN|MAX|PERCENTILE_CONT|MEDIAN|APPROX_COUNT_DISTINCT)\s*\(", RegexOptions.IgnoreCase))
        {
            var depth = 0;
            var i = m.Index + m.Length - 1;
            for (; i < sql.Length; i++)
            {
                if (sql[i] == '(') depth++;
                else if (sql[i] == ')' && --depth == 0) break;
            }
            if (i >= sql.Length) continue;
            var expr = sql[m.Index..(i + 1)];
            // nested inside an aggregate already captured
            if (found.Any(f => f.Item1.Contains(expr) && f.Item1 != expr)) continue;
            var alias = Regex.Match(sql[(i + 1)..], @"^\s+AS\s+[`""\[]?([A-Za-z_][A-Za-z0-9_]*)", RegexOptions.IgnoreCase);
            var name = alias.Success ? Humanize(alias.Groups[1].Value) : null;
            if (!found.Any(f => f.Item1 == expr)) found.Add((expr, name));
        }
        return found.Take(8).ToList();
    }

    private static string Humanize(string id)
    {
        var s = Regex.Replace(id, "_+", " ").Trim();
        return s.Length == 0 ? id : char.ToUpperInvariant(s[0]) + s[1..];
    }

    private static string Normalize(string? expr) =>
        Regex.Replace((expr ?? "").ToLowerInvariant().Replace("`", "").Replace("\"", ""), @"\s+|\b[a-z_][a-z0-9_]*\.", "");

    private static string Last(string name) => (name ?? "").Trim().Trim('`', '"', '[', ']').Split('.').Last().Trim('`', '"', '[', ']').ToLowerInvariant();

    private static string Join(List<string> names) =>
        names.Count <= 1 ? string.Join("", names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
}
