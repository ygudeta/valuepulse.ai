using System.Text;
using ValuePulse.Backend.Models.API.Semantic;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository.Graph;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// Guardrail against hallucinated ontology attributes: every attribute of an entity that is mapped to a table
    /// must resolve to a real physical column of that table. Used at generation (drop what doesn't resolve), on save
    /// and certify (reject), when serving the ontology (flag), and when querying data (read the resolved column).
    /// <para>
    /// The data route reads only an entity's first mapped table, so grounding uses that same table.
    /// </para>
    /// </summary>
    public sealed class OntologyGrounding
    {
        private readonly ArangoGraphService _arango;
        private readonly ILogger<OntologyGrounding> _logger;
        private readonly Dictionary<string, IReadOnlyList<ColumnVertex>> _cache = new(StringComparer.OrdinalIgnoreCase);

        public OntologyGrounding(ArangoGraphService arango, ILogger<OntologyGrounding> logger)
        {
            _arango = arango;
            _logger = logger;
        }

        /// <summary>Columns of an entity's grounding table, or null when the entity has no mapped table (nothing to ground against).</summary>
        public async Task<IReadOnlyList<ColumnVertex>?> ColumnsForAsync(BusinessEntity entity)
        {
            var tableId = entity?.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            return tableId == null ? null : await ColumnsForTableAsync(tableId);
        }

        public async Task<IReadOnlyList<ColumnVertex>?> ColumnsForTableAsync(string tableId)
        {
            var id = tableId.Contains('/') ? tableId : $"Table/{tableId}";
            if (_cache.TryGetValue(id, out var cached)) return cached;
            IReadOnlyList<ColumnVertex>? columns;
            try
            {
                columns = await _arango.GetColumnsForTable(id);
            }
            catch (Exception ex)
            {
                // Unknown, not "ungrounded": never flag attributes because the metadata store was unreachable.
                _logger.LogWarning(ex, "Could not load columns of {TableId} for attribute grounding.", LogSafe.Clean(id));
                return null;
            }
            // A table with no column metadata can't be checked either; treat it like an unmapped entity.
            columns = columns?.Count > 0 ? columns : null;
            if (columns != null) _cache[id] = columns;
            return columns;
        }

        /// <summary>Loads columns for every mapped entity, keyed by entity id. Unmapped/unknown entities are absent.</summary>
        public async Task<Dictionary<string, IReadOnlyList<ColumnVertex>>> ColumnsByEntityAsync(IEnumerable<BusinessEntity> entities)
        {
            var map = new Dictionary<string, IReadOnlyList<ColumnVertex>>(StringComparer.Ordinal);
            foreach (var e in entities ?? Enumerable.Empty<BusinessEntity>())
            {
                if (e?.Id == null) continue;
                var cols = await ColumnsForAsync(e);
                if (cols != null) map[e.Id] = cols;
            }
            return map;
        }

        /// <summary>Adds column, grounded and the entity's available columns to the API graph.</summary>
        public async Task<OntologyEntitiesGraph> DecorateAsync(OntologyEntitiesGraph graph, OntologyVertex ontology)
        {
            var columns = await ColumnsByEntityAsync(ontology?.Content?.Entities ?? new());
            var byKey = (ontology?.Content?.Entities ?? new()).Where(e => e.Id != null).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
            foreach (var node in graph.Entities)
            {
                if (node.Key != null && byKey.TryGetValue(node.Key, out var be))
                {
                    var tid = be.MappedTableIds?.FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
                    if (tid != null)
                    {
                        try
                        {
                            var t = await _arango.GetVertexByKeyAsync<TableVertex>("Table", tid.Contains('/') ? tid.Split('/').Last() : tid);
                            node.Table = t?.FullName ?? t?.Name;
                        }
                        catch (Exception ex)
                        {
                            _logger.LogDebug(ex, "Could not load table {TableId} for ontology entity {Entity}.", tid, node.Name);
                        }
                    }
                }
                if (node.Key == null || !columns.TryGetValue(node.Key, out var cols)) continue;
                node.Columns = cols
                    .Where(c => !string.IsNullOrEmpty(c.Name))
                    .OrderBy(c => c.OrdinalPosition ?? int.MaxValue)
                    .Select(c => new OntologyColumnDto { Name = c.Name, Type = c.DataType, Label = c.SemanticProfile?.DisplayName })
                    .ToList();
                foreach (var a in node.Attributes)
                {
                    var physical = Resolve(a.Name, a.Column, cols);
                    a.Column = physical;
                    a.Grounded = physical != null;
                }
            }
            return graph;
        }

        /// <summary>Names of attributes of <paramref name="entity"/> that match no column; empty when grounded or not checkable.</summary>
        public static List<string> Ungrounded(BusinessEntity entity, IReadOnlyList<ColumnVertex>? columns) =>
            columns == null
                ? new List<string>()
                : (entity.KeyAttributes ?? new()).Where(a => Resolve(a.Name, a.Column, columns) == null).Select(a => a.Name).ToList();

        // ------------------------------------------------------------------ pure resolution

        /// <summary>
        /// Resolves an attribute to a physical column name, or null when it matches nothing.
        /// Order: the declared column (must exist), then the attribute name against the physical column name,
        /// then the column's curated display name, then its synonyms / business role. No fuzzy or partial matching:
        /// a near-miss like "Delay Category" vs "delay_reason" must stay unmatched so a human decides.
        /// </summary>
        public static string? Resolve(string? attributeName, string? declaredColumn, IReadOnlyList<ColumnVertex>? columns)
        {
            if (columns == null || columns.Count == 0) return null;

            if (!string.IsNullOrWhiteSpace(declaredColumn))
            {
                var d = Normalize(declaredColumn);
                var hit = columns.FirstOrDefault(c => Normalize(c.Name) == d);
                // A declared column that doesn't exist is itself a hallucination: don't silently fall back to the name.
                return hit?.Name;
            }

            var n = Normalize(attributeName);
            if (n == null) return null;
            return columns.FirstOrDefault(c => Normalize(c.Name) == n)?.Name
                ?? columns.FirstOrDefault(c => Normalize(c.SemanticProfile?.DisplayName) == n)?.Name
                ?? columns.FirstOrDefault(c => c.SemanticProfile?.Synonyms?.Any(s => Normalize(s) == n) == true)?.Name
                ?? columns.FirstOrDefault(c => Normalize(c.BusinessRole) == n)?.Name;
        }

        /// <summary>
        /// Row identity column: the flagged primary key, else the conventional "&lt;table&gt;_id" or "id" column.
        /// Only exact conventional names are accepted (never another table's "*_id", which is a foreign key).
        /// Callers must still verify uniqueness over the rows they read.
        /// </summary>
        public static string? ResolvePrimaryKey(IReadOnlyList<ColumnVertex>? columns, string? tableName)
        {
            if (columns == null || columns.Count == 0) return null;
            var flagged = columns.FirstOrDefault(c => c.IsPrimaryKey && !string.IsNullOrEmpty(c.Name));
            if (flagged != null) return flagged.Name;

            var shortName = tableName?.Split('.').LastOrDefault()?.Trim('`', '"', '[', ']');
            if (!string.IsNullOrEmpty(shortName))
            {
                var conventional = columns.FirstOrDefault(c => string.Equals(c.Name, $"{shortName}_id", StringComparison.OrdinalIgnoreCase));
                if (conventional != null) return conventional.Name;
            }
            return columns.FirstOrDefault(c => string.Equals(c.Name, "id", StringComparison.OrdinalIgnoreCase))?.Name;
        }

        public static string? Normalize(string? s)
        {
            if (s == null) return null;
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s)
                if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            return sb.Length == 0 ? null : sb.ToString();
        }
    }
}
