using System.Globalization;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.API.Services.OntologyActions;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// The object explorer: search, filter (on properties and on linked objects), facets, paging and the object page for one
    /// object type. Every property is checked against the viewer's ontology visibility on the server: a property the
    /// viewer may not see is never selected, filtered, sorted, counted or charted, and asking for it is a 400 that does not
    /// say whether it exists. Rows are read with only the visible columns, so nothing hidden is in memory to leak.
    /// </summary>
    public partial class OntologyGraphExplorerService : IObjectExplorerQueries
    {
        public const int ExplorePageMax = 100;
        private const int ExploreFacetBuckets = 10;
        private const int ExploreHistogramBuckets = 8;
        private const int ExploreKeysMax = 5000;

        private sealed record ExploreProp(string Name, string Col, string Kind, string Temporal);

        private sealed class ExploreCtx
        {
            public BusinessEntity Entity = null!;
            public ConnectionDB Connection = null!;
            public string Dialect = "postgres";
            public string TableId = "";
            public string TableName = "";
            public SemanticViewVertex? View;
            public IReadOnlyList<ColumnVertex> Columns = Array.Empty<ColumnVertex>();
            public HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase);
            public List<ExploreProp> Props = new();
            public string IdCol = "";
            public ExploreProp IdProp = null!;
            public string From => $"{QuoteIdentifier(TableName, Dialect)} r";
        }

        private static string ExploreKind(string? type, out string temporal)
        {
            temporal = TemporalKind(type) ?? "";
            var t = (type ?? "").ToLowerInvariant();
            if (t.Contains("bool") || t == "bit") return "bool";
            if (temporal != "") return "date";
            if (IsNumericType(type)) return "number";
            return "text";
        }

        private static BusinessEntity? FindExploreEntity(List<BusinessEntity> all, string key) =>
            all.FirstOrDefault(e => e.ShortId == key || e.Id == key || e.Id == $"products.ontology.data.{key}.json");

        private async Task<(List<BusinessEntity> All, List<SemanticEdge> Rels, List<OntologyAction> Actions)> ExploreOntologyAsync(string productId)
        {
            await UseViewerAsync(productId);
            var ontology = await _arango.GetOntologyByProductIdAsync(productId);
            if (ontology?.Content == null) throw new ExploreException(404, "This product has no ontology.");
            return (ontology.Content.Entities ?? new(), ontology.Content.Relationships ?? new(), ontology.Content.Actions ?? new());
        }

        private async Task<ExploreCtx> ExploreCtxAsync(string productId, BusinessEntity? entity, ConnectionDB? connection = null)
        {
            if (entity == null || EntityHidden(entity)) throw new ExploreException(404, "This object type isn't available.");
            var tableId = entity.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            if (tableId == null) throw new ExploreException(404, "This object type isn't available.");
            connection ??= await GetProductConnectionAsync(productId) ?? throw new ExploreException(409, "The product has no data connection.");
            var view = await _semanticViewRepo.GetLatestViewForTableAsync(tableId);
            var tableName = await ResolveTableNameAsync(tableId, view);
            var cols = await SafeGetColumnsForTableAsync(tableId);
            var c = new ExploreCtx
            {
                Entity = entity, Connection = connection, Dialect = GetDialect(connection), TableId = tableId, TableName = tableName,
                View = view, Columns = cols, Hidden = HiddenColumns(entity, cols),
            };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in entity.KeyAttributes ?? new())
            {
                if (!_viewerIsOwner && string.Equals(a.Access, "owners", StringComparison.OrdinalIgnoreCase)) continue;
                var col = OntologyGrounding.Resolve(a.Name, a.Column, cols);
                if (col == null || c.Hidden.Contains(col) || !seen.Add(a.Name)) continue;
                var type = cols.FirstOrDefault(x => string.Equals(x.Name, col, StringComparison.OrdinalIgnoreCase))?.DataType;
                c.Props.Add(new ExploreProp(a.Name, col, ExploreKind(type, out var temporal), temporal));
            }
            var id = ResolvePkColumnName(cols, view, tableName);
            if (id == null)
            {
                try { id = (await ActionTargetAsync(productId, entity.Id, null)).KeyColumn; }
                catch (InvalidOperationException) { throw new ExploreException(409, $"{entity.Name} has no column that identifies one object, so it can't be explored."); }
            }
            id = cols.FirstOrDefault(x => string.Equals(x.Name, id, StringComparison.OrdinalIgnoreCase))?.Name ?? id;
            // an identity column the viewer may not see would put hidden values in object keys
            if (c.Hidden.Contains(id)) throw new ExploreException(404, "This object type isn't available.");
            c.IdCol = id;
            var idType = cols.FirstOrDefault(x => string.Equals(x.Name, id, StringComparison.OrdinalIgnoreCase))?.DataType;
            c.IdProp = new ExploreProp("id", id, ExploreKind(idType, out var idTemporal), idTemporal);
            return c;
        }

        private static ExploreProp ExploreProp_(ExploreCtx c, string? name) =>
            c.Props.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))
            // the same answer for a hidden property and one that doesn't exist
            ?? throw new ExploreException(400, "That property isn't available.");

        private static string Cast(string dialect) => dialect switch
        {
            "mysql" => "CHAR", "bigquery" or "databricks" => "STRING", "sqlserver" => "NVARCHAR(4000)", "oracle" => "VARCHAR2(4000)", _ => "VARCHAR",
        };

        private static string ExploreText(ExploreProp p, string alias, string dialect) =>
            p.Kind == "text" ? $"{alias}.{QuoteIdentifier(p.Col, dialect)}" : $"CAST({alias}.{QuoteIdentifier(p.Col, dialect)} AS {Cast(dialect)})";

        private static string ExploreLit(ExploreProp p, string? raw, string dialect)
        {
            raw ??= "";
            switch (p.Kind)
            {
                case "number":
                    if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) throw new ExploreException(400, $"{p.Name} needs a number.");
                    return d.ToString(CultureInfo.InvariantCulture);
                case "bool":
                    var yes = raw.Trim().ToLowerInvariant() is "true" or "1" or "yes" or "y";
                    return dialect == "sqlserver" ? (yes ? "1" : "0") : (yes ? "TRUE" : "FALSE");
                case "date":
                    if (!TryDay(raw, out _)) throw new ExploreException(400, $"{p.Name} needs a date.");
                    return TemporalLiteral(raw, p.Temporal == "" ? "date" : p.Temporal, dialect);
                default:
                    return "'" + EscapeSql(raw, dialect) + "'";
            }
        }

        private static string ExplorePredicate(ExploreProp p, ExploreFilter f, string alias, string dialect)
        {
            var op = (f.Op ?? "").Trim().ToLowerInvariant();
            var col = $"{alias}.{QuoteIdentifier(p.Col, dialect)}";
            var allowed = p.Kind switch
            {
                "text" => new[] { "eq", "neq", "contains", "starts", "empty", "notempty" },
                "bool" => new[] { "eq", "empty", "notempty" },
                _ => new[] { "eq", "neq", "gt", "gte", "lt", "lte", "empty", "notempty" },
            };
            if (!allowed.Contains(op)) throw new ExploreException(400, $"That condition doesn't apply to {p.Name}.");
            switch (op)
            {
                case "empty": return p.Kind == "text" ? $"({col} IS NULL OR {col} = '')" : $"{col} IS NULL";
                case "notempty": return p.Kind == "text" ? $"({col} IS NOT NULL AND {col} <> '')" : $"{col} IS NOT NULL";
                case "contains": return $"LOWER({col}) LIKE '%{LikeText(f.Value, dialect)}%'{LikeEscapeClause(dialect)}";
                case "starts": return $"LOWER({col}) LIKE '{LikeText(f.Value, dialect)}%'{LikeEscapeClause(dialect)}";
            }
            var lit = ExploreLit(p, f.Value, dialect);
            var sym = op switch { "eq" => "=", "neq" => "<>", "gt" => ">", "gte" => ">=", "lt" => "<", _ => "<=" };
            return $"{col} {sym} {lit}";
        }

        /// <summary>The visible text property that reads as the object's name (name, title, label), if there is one.</summary>
        private static ExploreProp? ExploreNameProp(ExploreCtx c) =>
            c.Props.FirstOrDefault(p => p.Kind == "text" && System.Text.RegularExpressions.Regex.IsMatch(p.Name, "name|title|label", System.Text.RegularExpressions.RegexOptions.IgnoreCase));

        /// <summary>Escapes text for a SQL string literal: quotes doubled, and backslashes doubled on dialects where a backslash escapes.</summary>
        private static string EscapeSql(string v, string dialect)
        {
            v = v.Replace("\0", "");
            if (dialect is "mysql" or "bigquery" or "databricks" or "snowflake" or "clickhouse") v = v.Replace("\\", "\\\\");
            return v.Replace("'", "''");
        }

        /// <summary>
        /// The typed text as a LIKE pattern body: % and _ (and the escape character itself) are matched literally.
        /// BigQuery and ClickHouse have no ESCAPE clause, so they escape with a backslash inside the pattern;
        /// every other dialect uses '!' together with the ESCAPE clause from <see cref="LikeEscapeClause"/>.
        /// Quote (and, where a backslash escapes in a string literal, backslash) escaping of the literal is kept.
        /// </summary>
        private static string LikeText(string? v, string dialect)
        {
            var t = (v ?? "").Trim().ToLowerInvariant().Replace("\0", "");
            if (dialect is "bigquery" or "clickhouse")
            {
                t = t.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
                return t.Replace("\\", "\\\\").Replace("'", "''");
            }
            t = t.Replace("!", "!!").Replace("%", "!%").Replace("_", "!_");
            return EscapeSql(t, dialect);
        }

        /// <summary>The clause that goes after the pattern literal (empty where the dialect has no ESCAPE clause).</summary>
        private static string LikeEscapeClause(string dialect) => dialect is "bigquery" or "clickhouse" ? "" : " ESCAPE '!'";

        /// <summary>The WHERE for the query. In lenient mode a condition the viewer can't use is dropped and counted.</summary>
        private async Task<(string Where, int Dropped)> ExploreWhereAsync(string productId, ExploreCtx c, ExploreQuery q, List<BusinessEntity> all, List<SemanticEdge> rels)
        {
            var parts = new List<string>();
            var dropped = 0;
            foreach (var f in q.Filters ?? new())
            {
                try { parts.Add(ExplorePredicate(ExploreProp_(c, f.Property), f, "r", c.Dialect)); }
                catch (ExploreException) when (q.Lenient) { dropped++; }
            }
            if (!string.IsNullOrWhiteSpace(q.Search))
            {
                var term = LikeText(q.Search, c.Dialect);
                var text = c.Props.Where(p => p.Kind == "text").Select(p => $"LOWER(r.{QuoteIdentifier(p.Col, c.Dialect)}) LIKE '%{term}%'{LikeEscapeClause(c.Dialect)}").ToList();
                parts.Add(text.Count == 0 ? "1 = 0" : "(" + string.Join(" OR ", text) + ")");
            }
            foreach (var l in q.Links ?? new())
            {
                try { parts.Add(await ExploreLinkPredicateAsync(productId, c, l, all, rels)); }
                catch (ExploreException) when (q.Lenient) { dropped++; }
            }
            if ((q.Computed?.Count ?? 0) > 0)
            {
                try { parts.Add("(" + await ComputedWhereAsync(productId, c, q.Computed!, all, rels) + ")"); }
                catch (ExploreException) when (q.Lenient) { dropped++; }
            }
            if (q.Keys != null)
            {
                var keys = q.Keys.Where(k => !string.IsNullOrEmpty(k)).Distinct().Take(ExploreKeysMax).ToList();
                if (keys.Count == 0) parts.Add("1 = 0");
                else
                {
                    var idCol = $"r.{QuoteIdentifier(c.IdCol, c.Dialect)}";
                    var chunks = keys.Chunk(500).Select(ch => $"{idCol} IN ({string.Join(", ", ch.Select(k => ExploreLit(c.IdProp, k, c.Dialect)))})");
                    parts.Add("(" + string.Join(" OR ", chunks) + ")");
                }
            }
            return (parts.Count == 0 ? "" : " WHERE " + string.Join(" AND ", parts), dropped);
        }

        private sealed record ExploreLinkInfoInternal(BusinessEntity Other, ExploreCtx Ctx, SemanticEdge Rel, List<(string LeftCol, string RightCol)> Pairs);

        private async Task<ExploreLinkInfoInternal> ExploreLinkAsync(string productId, ExploreCtx c, string link, List<BusinessEntity> all, List<SemanticEdge> rels)
        {
            const string unavailable = "That link isn't available.";
            var other = all.FirstOrDefault(e => e.Id == link) ?? throw new ExploreException(400, unavailable);
            var rel = rels.FirstOrDefault(r => (r.SourceEntityId == c.Entity.Id && r.TargetEntityId == other.Id) || (r.SourceEntityId == other.Id && r.TargetEntityId == c.Entity.Id))
                      ?? throw new ExploreException(400, unavailable);
            ExploreCtx oc;
            try { oc = await ExploreCtxAsync(productId, other, c.Connection); }
            catch (ExploreException) { throw new ExploreException(400, unavailable); }
            var pairs = DeclaredJoin(rel, c.Entity.Id, c.Columns, oc.Columns)
                        ?? ResolveAllLinkColumns(c.Columns, c.TableName, c.TableId, c.View, oc.Columns, oc.TableName, oc.TableId, oc.View);
            if (pairs.Count == 0) throw new ExploreException(400, unavailable);
            return new ExploreLinkInfoInternal(other, oc, rel, pairs);
        }

        private async Task<string> ExploreLinkPredicateAsync(string productId, ExploreCtx c, ExploreLinkFilter l, List<BusinessEntity> all, List<SemanticEdge> rels)
        {
            var info = await ExploreLinkAsync(productId, c, l.Link, all, rels);
            var d = c.Dialect;
            var join = string.Join(" OR ", info.Pairs.Select(p => $"l.{QuoteIdentifier(p.RightCol, d)} = r.{QuoteIdentifier(p.LeftCol, d)}"));
            var cond = $"({join})";
            if (l.Where != null) cond += " AND " + ExplorePredicate(ExploreProp_(info.Ctx, l.Where.Property), l.Where, "l", d);
            var from = $"FROM {QuoteIdentifier(info.Ctx.TableName, d)} l WHERE {cond}";
            switch ((l.Rule ?? "any").ToLowerInvariant())
            {
                case "any": return $"EXISTS (SELECT 1 {from})";
                case "none": return $"NOT EXISTS (SELECT 1 {from})";
                case "count":
                    var cmp = l.Cmp?.Trim();
                    if (cmp is not (">" or ">=" or "=" or "<" or "<=")) throw new ExploreException(400, "Choose how to compare the count.");
                    if (l.Count < 0 || l.Count > 1_000_000) throw new ExploreException(400, "The count must be between 0 and 1,000,000.");
                    return $"(SELECT COUNT(*) {from}) {cmp} {l.Count}";
                default: throw new ExploreException(400, "Choose has any, has none or a count.");
            }
        }

        private static string ExplorePage(ExploreCtx c, string cols, string where, string order, int limit, int skip)
        {
            var d = c.Dialect;
            var baseSql = $"FROM {c.From}{where}";
            switch (d)
            {
                case "sqlserver":
                    return skip > 0 ? $"SELECT {cols} {baseSql} {order} OFFSET {skip} ROWS FETCH NEXT {limit} ROWS ONLY" : $"SELECT TOP {limit} {cols} {baseSql} {order}";
                case "oracle":
                    return skip > 0 ? $"SELECT {cols} {baseSql} {order} OFFSET {skip} ROWS FETCH NEXT {limit} ROWS ONLY" : $"SELECT {cols} {baseSql} {order} FETCH FIRST {limit} ROWS ONLY";
                default:
                    return $"SELECT {cols} {baseSql} {order} LIMIT {limit}" + (skip > 0 ? $" OFFSET {skip}" : "");
            }
        }

        private static object? Cell(object? v) => v switch
        {
            null or DBNull => null,
            DateTime t => t.TimeOfDay == TimeSpan.Zero ? t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            DateTimeOffset t => t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            _ => v,
        };

        // ------------------------------------------------------------------ public reads

        public async Task<List<ExploreType>> ExploreTypesAsync(string productId)
        {
            var (all, _, _) = await ExploreOntologyAsync(productId);
            return all.Where(e => !EntityHidden(e) && e.MappedTableIds?.Any(t => !string.IsNullOrWhiteSpace(t)) == true)
                .Select(e => new ExploreType(e.Id, e.ShortId ?? e.Id, e.Name, e.Description)).ToList();
        }

        public async Task<string> EntityIdAsync(string productId, string entityKey)
        {
            var (all, _, _) = await ExploreOntologyAsync(productId);
            var e = FindExploreEntity(all, entityKey);
            if (e == null || EntityHidden(e)) throw new ExploreException(404, "This object type isn't available.");
            return e.Id;
        }

        public async Task<ExploreMeta> ExploreMetaAsync(string productId, string entityKey)
        {
            var (all, rels, _) = await ExploreOntologyAsync(productId);
            var c = await ExploreCtxAsync(productId, FindExploreEntity(all, entityKey));
            var links = new List<ExploreLinkInfo>();
            foreach (var r in rels.Where(r => r.SourceEntityId == c.Entity.Id || r.TargetEntityId == c.Entity.Id))
            {
                var otherId = r.SourceEntityId == c.Entity.Id ? r.TargetEntityId : r.SourceEntityId;
                if (links.Any(x => x.Id == otherId)) continue;
                try
                {
                    var info = await ExploreLinkAsync(productId, c, otherId, all, rels);
                    links.Add(new ExploreLinkInfo(otherId, info.Other.Name, r.RelationshipVerb ?? "", info.Ctx.Props.Select(p => new ExploreProperty(p.Name, p.Kind)).ToList()));
                }
                catch (ExploreException) { /* hidden or unresolvable: not offered */ }
            }
            var computedInfo = (await ComputedRulesAsync(productId, c, all, rels)).Select(r => new ExploreComputedInfo(r.Rule.Id, r.Rule.Name, r.Rule.Description, r.PartlyHidden)).ToList();
            return new ExploreMeta(c.Entity.Id, c.Entity.Name, c.Props.Select(p => new ExploreProperty(p.Name, p.Kind)).ToList(), links, c.IdCol == "" ? "" : "id", computedInfo);
        }

        public async Task<ExploreResult> ExploreAsync(string productId, string entityKey, ExploreQuery q)
        {
            var (all, rels, _) = await ExploreOntologyAsync(productId);
            var c = await ExploreCtxAsync(productId, FindExploreEntity(all, entityKey));
            var (where, dropped) = await ExploreWhereAsync(productId, c, q, all, rels);
            var limit = q.Limit <= 0 ? 50 : Math.Min(q.Limit, ExplorePageMax);
            var skip = Math.Max(0, q.Skip);
            var d = c.Dialect;
            var idQ = $"r.{QuoteIdentifier(c.IdCol, d)}";
            string order;
            if (string.IsNullOrWhiteSpace(q.Sort)) order = $"ORDER BY {idQ}";
            else
            {
                var sp = ExploreProp_(c, q.Sort);
                order = $"ORDER BY r.{QuoteIdentifier(sp.Col, d)} {(q.Desc ? "DESC" : "ASC")}, {idQ}";
            }
            var selected = new List<string> { c.IdCol };
            selected.AddRange(c.Props.Select(p => p.Col));
            var cols = string.Join(", ", selected.Select(s => $"r.{QuoteIdentifier(s, d)}"));
            var computed = await ComputedRulesAsync(productId, c, all, rels);
            foreach (var cr in computed) cols += ", " + cr.ValueSql;
            var countTask = ExecuteCountAsync(c.Connection, d, $"SELECT COUNT(*) AS cnt FROM {c.From}{where}", -1);
            var res = await ExecuteRawSqlAsync(c.Connection, ExplorePage(c, cols, where, order, limit, skip), d, limit, skip);
            var rows = new List<ExploreRow>();
            var nameIdx = c.Props.FindIndex(p => p == ExploreNameProp(c));
            foreach (var r in res?.Output?.Rows?.Data ?? new())
            {
                var id = Cell(r[0])?.ToString() ?? "";
                var values = c.Props.Select((_, i) => Cell(i + 1 < r.Count ? r[i + 1] : null)).ToList();
                for (var ci = 0; ci < computed.Count; ci++)
                {
                    var at = 1 + c.Props.Count + ci;
                    values.Add(ComputedCell(at < r.Count ? r[at] : null, computed[ci]));
                }
                var name = nameIdx >= 0 ? values[nameIdx]?.ToString() : null;
                rows.Add(new ExploreRow(id, string.IsNullOrWhiteSpace(name) ? $"{c.Entity.Name} {id}" : name, values));
            }
            var total = await countTask;
            if (total < 0) total = skip + rows.Count;
            var notice = dropped > 0 ? (dropped == 1 ? "1 filter uses a field you can't see and was left out." : $"{dropped} filters use a field you can't see and were left out.") : null;
            return new ExploreResult(total, skip, limit, c.Props.Select(p => p.Name).Concat(computed.Select(cr => cr.Rule.Name)).ToList(), rows, dropped, notice);
        }

        public async Task<(long Total, List<string> Keys)> SelectKeysAsync(string productId, string entityKey, ExploreQuery q, int max)
        {
            var (all, rels, _) = await ExploreOntologyAsync(productId);
            var c = await ExploreCtxAsync(productId, FindExploreEntity(all, entityKey));
            var (where, _) = await ExploreWhereAsync(productId, c, q, all, rels);
            var d = c.Dialect;
            var total = await ExecuteCountAsync(c.Connection, d, $"SELECT COUNT(*) AS cnt FROM {c.From}{where}", -1);
            if (total < 0) throw new ExploreException(500, "The matching objects couldn't be counted.");
            var keys = new List<string>();
            var idQ = $"r.{QuoteIdentifier(c.IdCol, d)}";
            // a page past the cap is never read: the caller refuses first
            while (keys.Count < Math.Min(total, max))
            {
                var n = (int)Math.Min(1000, Math.Min(total, max) - keys.Count);
                var res = await ExecuteRawSqlAsync(c.Connection, ExplorePage(c, idQ, where, $"ORDER BY {idQ}", n, keys.Count), d, n, keys.Count);
                var page = (res?.Output?.Rows?.Data ?? new()).Select(r => Cell(r[0])?.ToString() ?? "").ToList();
                if (page.Count == 0) break;
                keys.AddRange(page);
            }
            return (total, keys);
        }

        public async Task<bool> ActionVisibleAsync(string productId, string entityKey, string? actionKeyColumn, IReadOnlyList<string> fieldColumns)
        {
            var (all, _, _) = await ExploreOntologyAsync(productId);
            var c = await ExploreCtxAsync(productId, FindExploreEntity(all, entityKey));
            return !fieldColumns.Any(f => c.Hidden.Contains(f)) && (string.IsNullOrWhiteSpace(actionKeyColumn) || !c.Hidden.Contains(actionKeyColumn));
        }

        public async Task<List<string>> ActionKeysAsync(string productId, string entityKey, string? actionKeyColumn, IReadOnlyList<string> ids)
        {
            var (all, _, _) = await ExploreOntologyAsync(productId);
            var c = await ExploreCtxAsync(productId, FindExploreEntity(all, entityKey));
            if (string.IsNullOrWhiteSpace(actionKeyColumn) || string.Equals(actionKeyColumn, c.IdCol, StringComparison.OrdinalIgnoreCase)) return ids.ToList();
            var keyCol = c.Columns.FirstOrDefault(x => string.Equals(x.Name, actionKeyColumn, StringComparison.OrdinalIgnoreCase))?.Name;
            if (keyCol == null || c.Hidden.Contains(keyCol)) throw new ExploreException(400, "This action can't be run from the explorer.");
            var d = c.Dialect;
            var idCol = $"r.{QuoteIdentifier(c.IdCol, d)}";
            var result = new List<string>();
            foreach (var chunk in ids.Chunk(500))
            {
                var where = $" WHERE {idCol} IN ({string.Join(", ", chunk.Select(k => ExploreLit(c.IdProp, k, d)))})";
                var res = await ExecuteRawSqlAsync(c.Connection, ExplorePage(c, $"r.{QuoteIdentifier(keyCol, d)}", where, $"ORDER BY {idCol}", chunk.Length, 0), d, chunk.Length, 0);
                result.AddRange((res?.Output?.Rows?.Data ?? new()).Select(r => Cell(r[0])?.ToString() ?? ""));
            }
            return result;
        }

        public async Task<ExploreFacet> FacetAsync(string productId, string entityKey, string property, ExploreQuery q)
        {
            var (all, rels, _) = await ExploreOntologyAsync(productId);
            var c = await ExploreCtxAsync(productId, FindExploreEntity(all, entityKey));
            var p = ExploreProp_(c, property);
            var (where, _) = await ExploreWhereAsync(productId, c, q, all, rels);
            var d = c.Dialect;
            var col = $"r.{QuoteIdentifier(p.Col, d)}";
            var and = where == "" ? " WHERE " : where + " AND ";
            var head = await ExecuteRawSqlAsync(c.Connection, $"SELECT COUNT(*) AS n, COUNT({col}) AS nn FROM {c.From}{where}", d, 1, 0);
            var hr = head?.Output?.Rows?.Data?.FirstOrDefault();
            var total = hr != null && long.TryParse(hr[0]?.ToString(), out var t) ? t : 0;
            var filled = hr != null && hr.Count > 1 && long.TryParse(hr[1]?.ToString(), out var nn) ? nn : 0;
            var blank = total - filled;
            var buckets = new List<ExploreBucket>();
            if (p.Kind is "text" or "bool")
            {
                var res = await ExecuteRawSqlAsync(c.Connection,
                    $"SELECT {col} AS v, COUNT(*) AS n FROM {c.From}{and}{col} IS NOT NULL GROUP BY {col} ORDER BY n DESC, v", d, ExploreFacetBuckets, 0);
                foreach (var r in res?.Output?.Rows?.Data ?? new())
                {
                    var v = Cell(r[0])?.ToString() ?? "";
                    var n = long.TryParse(r[1]?.ToString(), out var nv) ? nv : 0;
                    buckets.Add(new ExploreBucket(v, n, v, null, null));
                }
                var other = Math.Max(0, filled - buckets.Sum(b => b.Count));
                return new ExploreFacet(p.Name, "values", total, blank, other, buckets);
            }
            // numbers and dates: equal-width ranges between the smallest and largest value
            var mm = await ExecuteRawSqlAsync(c.Connection, $"SELECT MIN({col}) AS lo, MAX({col}) AS hi FROM {c.From}{where}", d, 1, 0);
            var mr = mm?.Output?.Rows?.Data?.FirstOrDefault();
            if (filled == 0 || mr == null || Cell(mr[0]) == null || Cell(mr[1]) == null)
                return new ExploreFacet(p.Name, "histogram", total, blank, 0, buckets);
            var edges = new List<(string Label, string From, string To, string FromLit, string ToLit)>();
            if (p.Kind == "number")
            {
                var lo = Convert.ToDouble(mr[0], CultureInfo.InvariantCulture);
                var hi = Convert.ToDouble(mr[1], CultureInfo.InvariantCulture);
                var n = hi <= lo ? 1 : ExploreHistogramBuckets;
                var w = (hi - lo) / n;
                for (var i = 0; i < n; i++)
                {
                    var a = lo + w * i; var b = i == n - 1 ? hi : lo + w * (i + 1);
                    string F(double x) => x.ToString("0.####", CultureInfo.InvariantCulture);
                    edges.Add(($"{F(a)} to {F(b)}", F(a), F(b), a.ToString(CultureInfo.InvariantCulture), b.ToString(CultureInfo.InvariantCulture)));
                }
            }
            else
            {
                if (!TryDay(Cell(mr[0])!.ToString(), out var lo) || !TryDay(Cell(mr[1])!.ToString(), out var hi))
                    return new ExploreFacet(p.Name, "histogram", total, blank, 0, buckets);
                edges.AddRange(DateFacetEdges(lo, hi, p.Temporal == "" ? "date" : p.Temporal, d));
            }
            // upper bound is inclusive for numbers (last bucket) and the next day (exclusive) for dates
            string Case(int i, (string Label, string From, string To, string FromLit, string ToLit) e) =>
                p.Kind == "number"
                    ? $"SUM(CASE WHEN {col} >= {e.FromLit} AND {(i == edges.Count - 1 ? $"{col} <= {e.ToLit}" : $"{col} < {e.ToLit}")} THEN 1 ELSE 0 END) AS b{i}"
                    : $"SUM(CASE WHEN {col} >= {e.FromLit} AND {col} < {e.ToLit} THEN 1 ELSE 0 END) AS b{i}";
            var hist = await ExecuteRawSqlAsync(c.Connection, $"SELECT {string.Join(", ", edges.Select((e, i) => Case(i, e)))} FROM {c.From}{where}", d, 1, 0);
            var hrow = hist?.Output?.Rows?.Data?.FirstOrDefault();
            for (var i = 0; i < edges.Count; i++)
            {
                var n = hrow != null && i < hrow.Count && long.TryParse(hrow[i]?.ToString(), out var bv) ? bv : 0;
                buckets.Add(new ExploreBucket(edges[i].Label, n, null, edges[i].From, edges[i].To));
            }
            return new ExploreFacet(p.Name, "histogram", total, blank, Math.Max(0, filled - buckets.Sum(b => b.Count)), buckets);
        }

        /// <summary>
        /// Equal-width day ranges between the smallest and largest date of a date facet (at most <see cref="ExploreHistogramBuckets"/>).
        /// The upper literal is the day after the range's last day (exclusive). One day (lo == hi) gives exactly one range.
        /// </summary>
        internal static List<(string Label, string From, string To, string FromLit, string ToLit)> DateFacetEdges(DateTime lo, DateTime hi, string temporal, string dialect)
        {
            var edges = new List<(string Label, string From, string To, string FromLit, string ToLit)>();
            var days = Math.Max(0, (hi.Date - lo.Date).TotalDays); // lo == hi: one range "D to D" (days 0), never a second backwards one
            var n = (int)Math.Min(ExploreHistogramBuckets, days + 1);
            var step = (days + 1) / n;
            for (var i = 0; i < n; i++)
            {
                var a = lo.Date.AddDays(Math.Floor(step * i));
                var b = i == n - 1 ? hi.Date : lo.Date.AddDays(Math.Floor(step * (i + 1)) - 1);
                var al = a.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); var bl = b.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                edges.Add(($"{al} to {bl}", al, bl, TemporalLiteral(al, temporal, dialect), TemporalLiteral(b.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), temporal, dialect)));
            }
            return edges;
        }

        /// <summary>
        /// The (key column, value) pairs that identify this object's action runs: a run is keyed on its action's key column, which
        /// can differ from the identity column (a business code next to a row number). Column names lower case, as the filter compares them.
        /// </summary>
        internal static List<Dictionary<string, string>> HistoryKeys(IEnumerable<(string Column, string? Value)> actionKeys) =>
            actionKeys.Where(k => !string.IsNullOrWhiteSpace(k.Column) && !string.IsNullOrEmpty(k.Value))
                .Select(k => new Dictionary<string, string> { ["c"] = k.Column.ToLowerInvariant(), ["v"] = k.Value!.Trim() })
                .DistinctBy(x => (x["c"], x["v"])).ToList();

        public async Task<ExploreObject> ObjectAsync(string productId, string entityKey, string id)
        {
            var (all, rels, actions) = await ExploreOntologyAsync(productId);
            var c = await ExploreCtxAsync(productId, FindExploreEntity(all, entityKey));
            var d = c.Dialect;
            var linkInfos = new List<(ExploreLinkInfoInternal Info, SemanticEdge Rel)>();
            foreach (var r in rels.Where(r => r.SourceEntityId == c.Entity.Id || r.TargetEntityId == c.Entity.Id))
            {
                var otherId = r.SourceEntityId == c.Entity.Id ? r.TargetEntityId : r.SourceEntityId;
                if (linkInfos.Any(x => x.Info.Other.Id == otherId)) continue;
                try { linkInfos.Add((await ExploreLinkAsync(productId, c, otherId, all, rels), r)); } catch (ExploreException) { }
            }
            // visible columns plus the link columns (read to find the linked objects, never returned)
            var selected = new List<string> { c.IdCol };
            selected.AddRange(c.Props.Select(p => p.Col));
            selected.AddRange(linkInfos.SelectMany(x => x.Info.Pairs.Select(p => p.LeftCol)));
            // the key columns of this type's actions (runs are keyed on them, not always on the identity column; never returned)
            var actionKeyCols = actions.Where(a => a.EntityId == c.Entity.Id && !string.IsNullOrWhiteSpace(a.KeyColumn))
                .Select(a => c.Columns.FirstOrDefault(x => string.Equals(x.Name, a.KeyColumn, StringComparison.OrdinalIgnoreCase))?.Name)
                .Where(k => k != null && !c.Hidden.Contains(k)).Select(k => k!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            selected.AddRange(actionKeyCols);
            selected = selected.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var where = $" WHERE r.{QuoteIdentifier(c.IdCol, d)} = {ExploreLit(c.IdProp, id, d)}";
            var res = await ExecuteRawSqlAsync(c.Connection, ExplorePage(c, string.Join(", ", selected.Select(s => $"r.{QuoteIdentifier(s, d)}")), where, "", 2, 0), d, 2, 0);
            var row = res?.Output?.Rows?.Data?.FirstOrDefault() ?? throw new ExploreException(404, $"No {c.Entity.Name} has that key.");
            object? Val(string col) { var i = selected.FindIndex(s => string.Equals(s, col, StringComparison.OrdinalIgnoreCase)); return i >= 0 && i < row.Count ? Cell(row[i]) : null; }
            var props = c.Props.Select(p => new ExploreObjectProperty(p.Name, Val(p.Col))).ToList();
            var objComputed = await ComputedRulesAsync(productId, c, all, rels);
            if (objComputed.Count > 0)
            {
                var cres = await ExecuteRawSqlAsync(c.Connection, ExplorePage(c, string.Join(", ", objComputed.Select(cr => cr.ValueSql)), where, "", 2, 0), d, 2, 0);
                var crow = cres?.Output?.Rows?.Data?.FirstOrDefault();
                for (var ci = 0; ci < objComputed.Count; ci++)
                    props.Add(new ExploreObjectProperty(objComputed[ci].Rule.Name, ComputedCell(crow != null && ci < crow.Count ? crow[ci] : null, objComputed[ci])));
            }
            var nameProp = ExploreNameProp(c);
            var name = nameProp == null ? null : Val(nameProp.Col)?.ToString();
            var links = new List<ExploreObjectLink>();
            foreach (var (info, rel) in linkInfos)
            {
                var preds = info.Pairs.Select(p => (Val(p.LeftCol), p.RightCol)).Where(x => x.Item1 != null)
                    .Select(x => $"l.{QuoteIdentifier(x.RightCol, d)} = {ExploreLiteral(x.Item1!, d)}").ToList();
                if (preds.Count == 0) { links.Add(new ExploreObjectLink(info.Other.Id, info.Other.Name, rel.RelationshipVerb ?? "", 0, new())); continue; }
                var w = " WHERE " + string.Join(" OR ", preds);
                var oc = info.Ctx;
                var n = await ExecuteCountAsync(c.Connection, d, $"SELECT COUNT(*) AS cnt FROM {QuoteIdentifier(oc.TableName, d)} l{w}", 0);
                var items = new List<ExploreLinkedItem>();
                if (n > 0)
                {
                    var tp = ExploreNameProp(oc);
                    var cols = tp == null ? $"l.{QuoteIdentifier(oc.IdCol, d)}" : $"l.{QuoteIdentifier(oc.IdCol, d)}, l.{QuoteIdentifier(tp.Col, d)}";
                    var baseSql = d == "sqlserver" ? $"SELECT TOP 5 {cols} FROM {QuoteIdentifier(oc.TableName, d)} l{w} ORDER BY l.{QuoteIdentifier(oc.IdCol, d)}"
                        : d == "oracle" ? $"SELECT {cols} FROM {QuoteIdentifier(oc.TableName, d)} l{w} ORDER BY l.{QuoteIdentifier(oc.IdCol, d)} FETCH FIRST 5 ROWS ONLY"
                        : $"SELECT {cols} FROM {QuoteIdentifier(oc.TableName, d)} l{w} ORDER BY l.{QuoteIdentifier(oc.IdCol, d)} LIMIT 5";
                    var ir = await ExecuteRawSqlAsync(c.Connection, baseSql, d, 5, 0);
                    foreach (var x in ir?.Output?.Rows?.Data ?? new())
                    {
                        var iid = Cell(x[0])?.ToString() ?? "";
                        var nm = tp != null && x.Count > 1 ? Cell(x[1])?.ToString() : null;
                        items.Add(new ExploreLinkedItem(iid, string.IsNullOrWhiteSpace(nm) ? $"{info.Other.Name} {iid}" : nm));
                    }
                }
                links.Add(new ExploreObjectLink(info.Other.Id, info.Other.Name, rel.RelationshipVerb ?? "", n, items));
            }
            // an action whose fields touch a column this viewer may not see isn't offered
            var offered = actions.Where(a => a.Enabled && a.EntityId == c.Entity.Id
                    && !a.Fields.Any(f => c.Hidden.Contains(f.Column)) && (string.IsNullOrWhiteSpace(a.KeyColumn) || !c.Hidden.Contains(a.KeyColumn)))
                .Select(a => new ExploreObjectAction(a.Id, a.Name, a.RequiresApproval)).ToList();
            var history = new List<ExploreHistory>();
            try
            {
                var keys = HistoryKeys(actionKeyCols.Select(k => (k, Val(k)?.ToString())));
                var runs = await _arango.QueryAsync<OntologyActionRunDoc>(
                    "FOR r IN @@c FILTER r.productId == @p AND r.entityId == @e AND (r.keyValue == @k OR LENGTH(FOR x IN @ks FILTER x.c == LOWER(r.keyColumn) AND x.v == r.keyValue RETURN 1) > 0) SORT r.requestedAt DESC LIMIT 20 RETURN r",
                    new Dictionary<string, object> { { "@c", OntologyActionService.RunCollection }, { "p", productId }, { "e", c.Entity.Id }, { "k", id }, { "ks", keys } });
                history = runs.Select(r => new ExploreHistory(r.Key, r.ActionName, r.Status, r.RequestedBy, r.RequestedAt, r.DecidedBy, r.DecidedAt, r.Via, r.AppName)).ToList();
            }
            catch (Exception ex) { _logger.LogDebug(ex, "Action history not read for {Entity}", c.Entity.Id); }
            return new ExploreObject(id, string.IsNullOrWhiteSpace(name) ? $"{c.Entity.Name} {id}" : name, c.Entity.Id, c.Entity.Name, props, links, offered, history);
        }

        private static string ExploreLiteral(object v, string dialect) => ToSqlLiteral(v) ?? "NULL";
    }
}
