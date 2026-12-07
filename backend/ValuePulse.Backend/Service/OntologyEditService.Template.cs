using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Models.API.Semantic;
using ValuePulse.Backend.Models.Graph.Semantic;
using VDS.RDF;
using VDS.RDF.Parsing;
using ValuePulse.Backend.Models.Logging;

namespace ValuePulse.Backend.API.Service
{
    // ---------------------------------------------------------------- template import contracts

    public sealed class OntologyTemplateRequest
    {
        [JsonPropertyName("fileName")] public string? FileName { get; set; }
        [JsonPropertyName("content")] public string Content { get; set; } = "";
        /// <summary>Template entity name → table key to use ("" = skip). Missing = the automatic match.</summary>
        [JsonPropertyName("mapping")] public Dictionary<string, string>? Mapping { get; set; }
        /// <summary>Also add the product's tables that no template entity uses, as new entities (all their columns).</summary>
        [JsonPropertyName("addUnmatchedTables")] public bool AddUnmatchedTables { get; set; } = true;
    }

    public sealed class OntologyTemplatePreview
    {
        [JsonPropertyName("format")] public string Format { get; set; } = "";
        [JsonPropertyName("domain")] public string? Domain { get; set; }
        [JsonPropertyName("entities")] public List<TemplateEntityMatch> Entities { get; set; } = new();
        [JsonPropertyName("tables")] public List<TemplateTable> Tables { get; set; } = new();
        [JsonPropertyName("unmatchedTables")] public List<TemplateTable> UnmatchedTables { get; set; } = new();
        [JsonPropertyName("relationships")] public int Relationships { get; set; }
        [JsonPropertyName("relationshipsKept")] public int RelationshipsKept { get; set; }
        [JsonPropertyName("rules")] public int Rules { get; set; }
        [JsonPropertyName("rulesKept")] public int RulesKept { get; set; }
        [JsonPropertyName("hasOntology")] public bool HasOntology { get; set; }
        [JsonPropertyName("certified")] public bool Certified { get; set; }
        [JsonPropertyName("warnings")] public List<string> Warnings { get; set; } = new();
    }

    public sealed class TemplateEntityMatch
    {
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("description")] public string? Description { get; set; }
        [JsonPropertyName("tableHint")] public string? TableHint { get; set; }
        [JsonPropertyName("table")] public string? Table { get; set; }
        [JsonPropertyName("tableName")] public string? TableName { get; set; }
        [JsonPropertyName("score")] public double Score { get; set; }
        [JsonPropertyName("attributes")] public int Attributes { get; set; }
        [JsonPropertyName("attributesMatched")] public int AttributesMatched { get; set; }
        [JsonPropertyName("unmatchedAttributes")] public List<string> UnmatchedAttributes { get; set; } = new();
    }

    public sealed class TemplateTable
    {
        [JsonPropertyName("key")] public string Key { get; set; } = "";
        [JsonPropertyName("name")] public string Name { get; set; } = "";
        [JsonPropertyName("columns")] public int Columns { get; set; }
    }

    /// <summary>An ontology read from a file: names, descriptions, hints of the tables and columns it came from.</summary>
    internal sealed class OntologyTemplate
    {
        public string Format = "";
        public string? Domain, Description;
        public List<TEntity> Entities = new();
        public List<TRelation> Relationships = new();
        public List<TRule> Rules = new();

        internal sealed class TEntity
        {
            public string Name = "", Type = "Object";
            public string? Description, Symbol, Color, TableHint;
            public List<TAttr> Attributes = new();
        }
        internal sealed class TAttr { public string Name = "", DataType = "string"; public string? Description, ColumnHint; }
        internal sealed class TRelation { public string Source = "", Target = "", Verb = ""; public string? Inverse, Description, Cardinality; }
        internal sealed class TRule
        {
            public string Id = "", Name = "", Kind = "", AppliesTo = "", Severity = "hard";
            public string? Description, Pack, Citation, Source;
            public double? Penalty;
            public bool Enabled = true;
            public JsonElement? Params;
        }

        // ------------------------------------------------------------ parsing
        public static OntologyTemplate Parse(string fileName, string content)
        {
            var name = (fileName ?? "").ToLowerInvariant();
            var trimmed = content.TrimStart();
            if (trimmed.StartsWith("{") && trimmed.Contains("\"valuepulse-ontology\""))
                return FromValuePulse(content);
            IGraph g = new Graph();
            if (name.EndsWith(".jsonld") || trimmed.StartsWith("[") || trimmed.StartsWith("{"))
            {
                var store = new TripleStore();
                new JsonLdParser().Load(store, new StringReader(content));
                foreach (var gr in store.Graphs) g.Merge(gr);
                return FromRdf(g, "JSON-LD");
            }
            if (name.EndsWith(".owl") || name.EndsWith(".rdf") || name.EndsWith(".xml") || trimmed.StartsWith("<"))
            {
                new RdfXmlParser().Load(g, new StringReader(content));
                return FromRdf(g, "OWL / RDF-XML");
            }
            new TurtleParser().Load(g, new StringReader(content));
            return FromRdf(g, "Turtle");
        }

        private static OntologyTemplate FromValuePulse(string content)
        {
            using var doc = JsonDocument.Parse(content);
            var r = doc.RootElement;
            string? S(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var t = new OntologyTemplate { Format = "ValuePulse ontology", Domain = S(r, "domain"), Description = S(r, "description") };
            var idToName = new Dictionary<string, string>();
            foreach (var e in r.GetProperty("entities").EnumerateArray())
            {
                var te = new TEntity
                {
                    Name = S(e, "name") ?? "", Type = S(e, "type") ?? "Object", Description = S(e, "description"),
                    Symbol = S(e, "symbol"), Color = S(e, "color"), TableHint = S(e, "table"),
                };
                if (e.TryGetProperty("attributes", out var attrs))
                    foreach (var a in attrs.EnumerateArray())
                        te.Attributes.Add(new TAttr { Name = S(a, "name") ?? "", DataType = S(a, "dataType") ?? "string", Description = S(a, "description"), ColumnHint = S(a, "column") });
                t.Entities.Add(te);
                if (S(e, "id") is { } id) idToName[id] = te.Name;
            }
            if (r.TryGetProperty("relationships", out var rels))
                foreach (var x in rels.EnumerateArray())
                    t.Relationships.Add(new TRelation
                    {
                        Source = idToName.GetValueOrDefault(S(x, "source") ?? "", S(x, "source") ?? ""),
                        Target = idToName.GetValueOrDefault(S(x, "target") ?? "", S(x, "target") ?? ""),
                        Verb = S(x, "verb") ?? "", Inverse = S(x, "inverse"), Description = S(x, "description"), Cardinality = S(x, "cardinality"),
                    });
            if (r.TryGetProperty("rules", out var rules))
                foreach (var x in rules.EnumerateArray())
                {
                    var rp = x.TryGetProperty("params", out var pv) && pv.ValueKind == JsonValueKind.Object ? pv.Clone() : (JsonElement?)null;
                    // a limit linked to data names its entity by id in the file: keep the entity *name* so it can be re-pointed
                    if (rp is { } p0 && p0.TryGetProperty("limitFrom", out var lf) && lf.TryGetProperty("entity", out var le)
                        && idToName.TryGetValue(le.GetString() ?? "", out var lfName))
                    {
                        var node = System.Text.Json.Nodes.JsonNode.Parse(p0.GetRawText())!.AsObject();
                        node["limitFrom"]!["entity"] = lfName;
                        rp = JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();
                    }
                    t.Rules.Add(new TRule
                    {
                        Id = S(x, "id") ?? "", Name = S(x, "name") ?? "", Description = S(x, "description"), Kind = S(x, "kind") ?? "",
                        AppliesTo = idToName.GetValueOrDefault(S(x, "appliesTo") ?? "", S(x, "appliesTo") ?? ""),
                        Severity = S(x, "severity") ?? "hard", Pack = S(x, "pack"), Citation = S(x, "citation"), Source = S(x, "source"),
                        Penalty = x.TryGetProperty("penalty", out var pen) && pen.ValueKind == JsonValueKind.Number ? pen.GetDouble() : null,
                        Enabled = !x.TryGetProperty("enabled", out var en) || en.ValueKind != JsonValueKind.False,
                        Params = rp,
                    });
                }
            return t;
        }

        private static OntologyTemplate FromRdf(IGraph g, string format)
        {
            const string RDF = "http://www.w3.org/1999/02/22-rdf-syntax-ns#", RDFS = "http://www.w3.org/2000/01/rdf-schema#", OWL = "http://www.w3.org/2002/07/owl#";
            string Local(INode n) => n is IUriNode u ? Regex.Replace(u.Uri.ToString(), @"^.*[/#]", "") : n.ToString();
            IEnumerable<INode> Subjects(string type) => g.GetTriplesWithPredicateObject(g.CreateUriNode(UriFactory.Create(RDF + "type")), g.CreateUriNode(UriFactory.Create(type))).Select(x => x.Subject).Distinct();
            IEnumerable<INode> Values(INode s, string predicateLocalOrIri) => g.GetTriplesWithSubject(s)
                .Where(x => x.Predicate is IUriNode p && (p.Uri.ToString() == predicateLocalOrIri || Local(p) == predicateLocalOrIri)).Select(x => x.Object);
            string? Text(INode s, string p) => Values(s, p).Select(o => o is ILiteralNode l ? l.Value : o is IUriNode u ? u.Uri.ToString() : null).FirstOrDefault(v => v != null);
            INode? Ref(INode s, string p) => Values(s, p).FirstOrDefault(o => o is IUriNode);
            string LabelOf(INode n) => Text(n, RDFS + "label") ?? Regex.Replace(Local(n), "([a-z])([A-Z])", "$1 $2");

            var t = new OntologyTemplate { Format = format };
            var onto = Subjects(OWL + "Ontology").FirstOrDefault();
            if (onto != null) { t.Domain = Text(onto, RDFS + "label"); t.Description = Text(onto, RDFS + "comment"); }
            var classes = new Dictionary<string, TEntity>();
            foreach (var c in Subjects(OWL + "Class").OfType<IUriNode>())
            {
                var e = new TEntity
                {
                    Name = LabelOf(c), Description = Text(c, RDFS + "comment"), Symbol = Text(c, "symbol"), Color = Text(c, "color"),
                    TableHint = Text(c, "sourceTable"),
                };
                classes[c.Uri.ToString()] = e;
                t.Entities.Add(e);
            }
            foreach (var p in Subjects(OWL + "DatatypeProperty").OfType<IUriNode>())
            {
                var dom = Ref(p, RDFS + "domain") as IUriNode;
                if (dom == null || !classes.TryGetValue(dom.Uri.ToString(), out var e)) continue;
                var range = (Ref(p, RDFS + "range") as IUriNode)?.Uri.ToString() ?? "";
                var type = Regex.Replace(range, @"^.*#", "").ToLowerInvariant() switch
                {
                    "integer" or "int" or "long" => "integer", "decimal" or "double" or "float" => "decimal", "date" => "date",
                    "datetime" => "datetime", "boolean" => "boolean", _ => "string",
                };
                var col = Text(p, "sourceColumn");
                e.Attributes.Add(new TAttr { Name = LabelOf(p), DataType = type, Description = Text(p, RDFS + "comment"), ColumnHint = col });
            }
            foreach (var p in Subjects(OWL + "ObjectProperty").OfType<IUriNode>())
            {
                if (Ref(p, RDFS + "domain") is not IUriNode d || Ref(p, RDFS + "range") is not IUriNode r) continue;
                if (!classes.TryGetValue(d.Uri.ToString(), out var se) || !classes.TryGetValue(r.Uri.ToString(), out var te)) continue;
                var inv = Ref(p, OWL + "inverseOf");
                t.Relationships.Add(new TRelation { Source = se.Name, Target = te.Name, Verb = LabelOf(p), Description = Text(p, RDFS + "comment"), Inverse = inv == null ? null : LabelOf(inv) });
            }
            // drop the inverse twin of each relationship (exported both ways)
            t.Relationships = t.Relationships.Where(x => !t.Relationships.Any(y => y != x && y.Inverse == x.Verb && y.Source == x.Target && y.Target == x.Source && string.CompareOrdinal(y.Verb, x.Verb) < 0)).ToList();
            foreach (var n in g.Triples.Where(x => x.Predicate is IUriNode pr && pr.Uri.ToString() == RDF + "type" && Local(x.Object) == "DecisionRule").Select(x => x.Subject).Distinct())
            {
                var applies = Ref(n, "appliesTo") as IUriNode;
                var ps = Text(n, "params");
                JsonElement? pe = null;
                try { if (ps != null) pe = JsonDocument.Parse(ps).RootElement.Clone(); } catch (JsonException) { }
                t.Rules.Add(new TRule
                {
                    Id = Uri.UnescapeDataString(Local(n)), Name = LabelOf(n), Description = Text(n, RDFS + "comment"), Kind = Text(n, "ruleKind") ?? "",
                    AppliesTo = applies != null && classes.TryGetValue(applies.Uri.ToString(), out var ae) ? ae.Name : "",
                    Severity = Text(n, "severity") ?? "hard", Citation = Text(n, "citation"), Source = Text(n, RDFS + "seeAlso"),
                    Penalty = double.TryParse(Text(n, "penalty"), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var pv) ? pv : null,
                    Enabled = Text(n, "enabled") != "false", Params = pe,
                });
            }
            return t;
        }
    }

    public sealed partial class OntologyEditService
    {
        private sealed record ProductTable(string Key, string Name, string Short, IReadOnlyList<ValuePulse.Backend.Models.Graph.ColumnVertex> Columns);

        private async Task<List<ProductTable>> ProductTablesAsync(long productId, CancellationToken ct)
        {
            var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == _user.CompanyId, ct)
                          ?? throw new OntologyEditException(StatusCodes.Status404NotFound, "Product not found.");
            var assetIds = product.Assets ?? new List<long>();
            var repoIds = await _db.Products.AsNoTracking().Where(p => assetIds.Contains(p.Id) && p.RepositoryId != null).Select(p => p.RepositoryId!).ToListAsync(ct);
            if (!string.IsNullOrEmpty(product.RepositoryId)) repoIds.Add(product.RepositoryId);
            // plus tables the current ontology already uses (e.g. a policy table added to the ontology but not as an asset)
            var current = await _arango.GetOntologyByProductIdAsync(productId.ToString());
            repoIds.AddRange((current?.Content?.Entities ?? new()).SelectMany(e => e.MappedTableIds ?? new()).Where(x => !string.IsNullOrWhiteSpace(x)));
            var list = new List<ProductTable>();
            foreach (var key in repoIds.Distinct())
            {
                var k = key.Split('/').Last();
                var t = await _arango.GetVertexByKeyAsync<ValuePulse.Backend.Models.Graph.TableVertex>("Table", k);
                if (t == null) continue;
                var name = t.FullName ?? t.Name ?? k;
                list.Add(new ProductTable(k, name, name.Split('.').Last(), await _grounding.ColumnsForTableAsync(k) ?? new List<ValuePulse.Backend.Models.Graph.ColumnVertex>()));
            }
            return list;
        }

        // ------------------------------------------------------------ matching (names, hints, column overlap)
        /// <summary>Common abbreviations in column names, so "Minimum Rest Hours" meets min_rest_hours.</summary>
        private static readonly Dictionary<string, string> Abbreviations = new()
        {
            ["min"] = "minimum", ["max"] = "maximum", ["pct"] = "percent", ["perc"] = "percent", ["qty"] = "quantity", ["amt"] = "amount",
            ["num"] = "number", ["no"] = "number", ["nbr"] = "number", ["cnt"] = "count", ["avg"] = "average", ["dt"] = "date",
            ["ts"] = "timestamp", ["desc"] = "description", ["addr"] = "address", ["dept"] = "department", ["emp"] = "employee",
            ["cust"] = "customer", ["prod"] = "product", ["wh"] = "warehouse", ["dc"] = "distribution_center", ["hr"] = "hour", ["hrs"] = "hour",
            ["workday"] = "day", ["workdays"] = "day",
        };

        private static HashSet<string> Tokens(string? s)
        {
            var x = Regex.Replace(s ?? "", "([a-z0-9])([A-Z])", "$1 $2").ToLowerInvariant();
            return Regex.Split(x, "[^a-z0-9]+").Where(w => w.Length > 0)
                .SelectMany(w => (Abbreviations.TryGetValue(w, out var full) ? full : w).Split('_'))
                .Select(w => w.Length > 3 && w.EndsWith("s") && !w.EndsWith("ss") ? w[..^1] : w).ToHashSet();
        }
        private static string Norm(string? s) => string.Join("_", Tokens(s).OrderBy(x => x));

        private static double Similar(string? a, string? b)
        {
            var ta = Tokens(a); var tb = Tokens(b);
            if (ta.Count == 0 || tb.Count == 0) return 0;
            if (ta.SetEquals(tb)) return 1;
            var inter = ta.Intersect(tb).Count();
            if (inter == Math.Min(ta.Count, tb.Count)) return 0.8;
            return (double)inter / ta.Union(tb).Count();
        }

        private static string? MatchColumn(OntologyTemplate.TAttr a, IReadOnlyList<ValuePulse.Backend.Models.Graph.ColumnVertex> cols)
        {
            var hint = a.ColumnHint?.Split('.').Last();
            var exact = cols.FirstOrDefault(c => hint != null && string.Equals(c.Name, hint, StringComparison.OrdinalIgnoreCase))
                        ?? cols.FirstOrDefault(c => hint != null && Norm(c.Name) == Norm(hint))
                        ?? cols.FirstOrDefault(c => Norm(c.Name) == Norm(a.Name));
            if (exact != null) return exact.Name;
            var best = cols.Select(c => (c, s: Math.Max(Similar(a.Name, c.Name), hint == null ? 0 : Similar(hint, c.Name)))).OrderByDescending(x => x.s).FirstOrDefault();
            return best.c != null && best.s >= 0.6 ? best.c.Name : null;
        }

        private static Dictionary<string, (ProductTable? Table, double Score)> MatchEntities(OntologyTemplate t, List<ProductTable> tables, Dictionary<string, string>? overrides)
        {
            var result = new Dictionary<string, (ProductTable?, double)>();
            var pairs = new List<(OntologyTemplate.TEntity E, ProductTable T, double S)>();
            foreach (var e in t.Entities)
                foreach (var tb in tables)
                {
                    var hintShort = e.TableHint?.Split('.').Last();
                    var name = Math.Max(Similar(e.Name, tb.Short), hintShort == null ? 0 : (Norm(hintShort) == Norm(tb.Short) ? 1 : Similar(hintShort, tb.Short)));
                    var cols = e.Attributes.Count == 0 ? 0 : (double)e.Attributes.Count(a => MatchColumn(a, tb.Columns) != null) / e.Attributes.Count;
                    pairs.Add((e, tb, 0.6 * name + 0.4 * cols));
                }
            var usedTables = new HashSet<string>();
            if (overrides != null)
                foreach (var e in t.Entities)
                    if (overrides.TryGetValue(e.Name, out var key))
                    {
                        var tb = tables.FirstOrDefault(x => x.Key == key);
                        result[e.Name] = (tb, tb == null ? 0 : pairs.First(p => p.E == e && p.T == tb).S);
                        if (tb != null) usedTables.Add(tb.Key);
                    }
            foreach (var (e, tb, s) in pairs.OrderByDescending(p => p.S))
            {
                if (result.ContainsKey(e.Name) || usedTables.Contains(tb.Key) || s < 0.35) continue;
                result[e.Name] = (tb, s);
                usedTables.Add(tb.Key);
            }
            foreach (var e in t.Entities) result.TryAdd(e.Name, (null, 0));
            return result;
        }

        private static OntologyTemplate ParseTemplate(OntologyTemplateRequest r)
        {
            if (string.IsNullOrWhiteSpace(r.Content)) throw new OntologyEditException(StatusCodes.Status400BadRequest, "Choose an ontology file.");
            try
            {
                var t = OntologyTemplate.Parse(r.FileName ?? "", r.Content);
                if (t.Entities.Count == 0) throw new OntologyEditException(StatusCodes.Status400BadRequest, "The file has no classes (owl:Class) or entities to import.");
                return t;
            }
            catch (OntologyEditException) { throw; }
            catch (Exception ex)
            {
                throw new OntologyEditException(StatusCodes.Status400BadRequest, $"The file could not be read as an ontology ({ex.GetType().Name}: {ex.Message.Split('\n')[0]}).");
            }
        }

        /// <summary>What applying the file would do: each template entity's table and column matches, what doesn't match.</summary>
        public async Task<OntologyTemplatePreview> PreviewTemplateAsync(long productId, OntologyTemplateRequest request, CancellationToken ct = default)
        {
            var t = ParseTemplate(request);
            var tables = await ProductTablesAsync(productId, ct);
            if (tables.Count == 0) throw new OntologyEditException(StatusCodes.Status409Conflict, "This product has no tables yet. Add data assets to it first.");
            var match = MatchEntities(t, tables, request.Mapping);
            var existing = await _arango.GetOntologyByProductIdAsync(productId.ToString());
            var preview = new OntologyTemplatePreview
            {
                Format = t.Format, Domain = t.Domain, Relationships = t.Relationships.Count, Rules = t.Rules.Count,
                HasOntology = existing?.Content != null, Certified = existing?.Certification?.Status == "certified",
                Tables = tables.Select(x => new TemplateTable { Key = x.Key, Name = x.Name, Columns = x.Columns.Count }).OrderBy(x => x.Name).ToList(),
            };
            foreach (var e in t.Entities)
            {
                var (tb, score) = match[e.Name];
                var m = new TemplateEntityMatch { Name = e.Name, Description = e.Description, TableHint = e.TableHint, Table = tb?.Key, TableName = tb?.Name, Score = Math.Round(score, 2), Attributes = e.Attributes.Count };
                if (tb != null)
                    foreach (var a in e.Attributes)
                        if (MatchColumn(a, tb.Columns) != null) m.AttributesMatched++; else m.UnmatchedAttributes.Add(a.Name);
                preview.Entities.Add(m);
            }
            var matched = preview.Entities.Where(x => x.Table != null).Select(x => x.Name).ToHashSet();
            preview.RelationshipsKept = t.Relationships.Count(r => matched.Contains(r.Source) && matched.Contains(r.Target));
            preview.RulesKept = t.Rules.Count(r => matched.Contains(r.AppliesTo));
            var used = preview.Entities.Where(x => x.Table != null).Select(x => x.Table!).ToHashSet();
            preview.UnmatchedTables = preview.Tables.Where(x => !used.Contains(x.Key)).ToList();
            if (preview.Entities.All(x => x.Table == null)) preview.Warnings.Add("No class of the file matches a table of this product.");
            return preview;
        }

        /// <summary>Builds this product's ontology from the file: matched entities on their tables, relationships and decision
        /// rules between them, optionally the leftover tables as new entities. Saved as a draft to review and certify.</summary>
        public async Task<OntologyEntitiesGraph> ApplyTemplateAsync(long productId, OntologyTemplateRequest request, CancellationToken ct = default)
        {
            var t = ParseTemplate(request);
            var tables = await ProductTablesAsync(productId, ct);
            if (tables.Count == 0) throw new OntologyEditException(StatusCodes.Status409Conflict, "This product has no tables yet. Add data assets to it first.");
            var match = MatchEntities(t, tables, request.Mapping);
            var name = await _db.Users.AsNoTracking().Where(u => u.Id == _user.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct);
            var who = (_user.UserId, name ?? $"User {_user.UserId}");
            var now = DateTime.UtcNow;

            var entities = new List<BusinessEntity>();
            var idOf = new Dictionary<string, string>(StringComparer.Ordinal);
            var usedKeys = new HashSet<string>();
            string KeyFor(string n)
            {
                var b = $"products.ontology.data.{Kebab(n)}"; var k = $"{b}.json";
                for (var i = 2; usedKeys.Contains(k); i++) k = $"{b}-{i}.json";
                usedKeys.Add(k); return k;
            }
            var droppedAttrs = 0;
            foreach (var e in t.Entities)
            {
                var (tb, _) = match[e.Name];
                if (tb == null) continue;
                var id = KeyFor(e.Name);
                idOf[e.Name] = id;
                var attrs = new List<EntityAttribute>();
                foreach (var a in e.Attributes)
                {
                    var col = MatchColumn(a, tb.Columns);
                    if (col == null) { droppedAttrs++; continue; }
                    attrs.Add(new EntityAttribute { Name = Clean(a.Name), DataType = a.DataType, Description = a.Description ?? "", Column = col });
                }
                entities.Add(new BusinessEntity
                {
                    Id = id, ShortId = Kebab(e.Name), Name = Clean(e.Name), Description = e.Description ?? "", Type = e.Type,
                    Symbol = e.Symbol ?? "", Color = e.Color ?? "oklch(70% 0.165 254.624)", MappedTableIds = new List<string> { tb.Key },
                    KeyAttributes = attrs, Review = null,
                });
            }
            var added = new List<string>();
            if (request.AddUnmatchedTables)
            {
                var used = entities.SelectMany(x => x.MappedTableIds).ToHashSet();
                foreach (var tb in tables.Where(x => !used.Contains(x.Key)))
                {
                    var en = Regex.Replace(Regex.Replace(tb.Short, "[_\\-]+", " "), "\\b[a-z]", m => m.Value.ToUpperInvariant()).Trim();
                    var id = KeyFor(en);
                    entities.Add(new BusinessEntity
                    {
                        Id = id, ShortId = Kebab(en), Name = en, Description = $"Table {tb.Name} (not in the template; describe it).", Type = "Object",
                        Symbol = "", Color = "oklch(70% 0.165 254.624)", MappedTableIds = new List<string> { tb.Key }, Review = null,
                        KeyAttributes = tb.Columns.Select(c => new EntityAttribute
                        {
                            Name = Regex.Replace(Regex.Replace(c.Name, "[_\\-]+", " "), "\\b[a-z]", m => m.Value.ToUpperInvariant()).Trim(),
                            DataType = OntologyAgent.NormalizeColumnType(c.DataType), Description = c.Description ?? "", Column = c.Name,
                        }).ToList(),
                    });
                    added.Add(en);
                }
            }
            if (entities.Count == 0)
                throw new OntologyEditException(StatusCodes.Status422UnprocessableEntity, "No class of the file matches a table of this product, so nothing would be imported.");

            var rels = t.Relationships.Where(r => idOf.ContainsKey(r.Source) && idOf.ContainsKey(r.Target)).Select(r => new SemanticEdge
            {
                SourceEntityId = idOf[r.Source], TargetEntityId = idOf[r.Target], RelationshipVerb = Verb(r.Verb), InverseVerb = Verb(r.Inverse ?? ""),
                Description = r.Description ?? "", Cardinality = r.Cardinality ?? "N:1",
            }).GroupBy(r => EdgeId(r.SourceEntityId, r.TargetEntityId, r.RelationshipVerb)).Select(g => g.First()).ToList();

            var rules = new List<DecisionRule>();
            foreach (var r in t.Rules.Where(r => idOf.ContainsKey(r.AppliesTo)))
            {
                var ps = r.Params;
                if (ps is { } p && p.TryGetProperty("limitFrom", out var lf) && lf.ValueKind == JsonValueKind.Object)
                {
                    var node = System.Text.Json.Nodes.JsonNode.Parse(p.GetRawText())!.AsObject();
                    var srcName = lf.TryGetProperty("entity", out var le) ? le.GetString() ?? "" : "";
                    if (idOf.TryGetValue(srcName, out var srcId)) node["limitFrom"]!["entity"] = srcId;
                    else node.Remove("limitFrom"); // its policy entity isn't here: the rule keeps its typed limit (if any)
                    ps = JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();
                }
                rules.Add(new DecisionRule
                {
                    Id = string.IsNullOrWhiteSpace(r.Id) ? $"custom.{Kebab(r.Name)}" : r.Id, Name = r.Name, Description = r.Description, Kind = r.Kind,
                    AppliesTo = idOf[r.AppliesTo], Severity = r.Severity, Penalty = r.Penalty, Enabled = r.Enabled, Pack = r.Pack,
                    Citation = r.Citation, Source = r.Source, Params = ps, UpdatedBy = who.Item2, UpdatedAt = now,
                });
            }

            var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString());
            var isNew = ontology?.Content == null;
            ontology ??= new OntologyVertex { Key = $"ontology_{productId}", ProductId = productId.ToString(), Status = "Draft", TypeColors = new() };
            ontology.History ??= new();
            ontology.Content = new BusinessOntology
            {
                Domain = t.Domain ?? ontology.Content?.Domain ?? "", Description = t.Description ?? ontology.Content?.Description ?? "",
                Entities = entities, Relationships = rels, Rules = rules,
            };
            var skipped = t.Entities.Where(e => !idOf.ContainsKey(e.Name)).Select(e => e.Name).ToList();
            var summary = $"Built from {request.FileName ?? "an ontology file"} ({t.Format}): {idOf.Count} of {t.Entities.Count} entities matched to tables, "
                          + $"{rels.Count} relationship(s), {rules.Count} decision rule(s)"
                          + (added.Count > 0 ? $"; {added.Count} table(s) added as new entities ({List(added)})" : "")
                          + (skipped.Count > 0 ? $"; not matched: {List(skipped)}" : "")
                          + (droppedAttrs > 0 ? $"; {droppedAttrs} attribute(s) with no matching column left out" : "") + ". Review and certify.";
            Record(ontology, who, "edit", summary, now);
            if (ontology.Certification?.Status == "certified")
            {
                ontology.Certification.Status = "draft";
                Record(ontology, who, "uncertify", "Certification removed because the ontology was rebuilt from a file.", now);
            }
            ontology.Version = isNew ? 2 : Math.Max(1, ontology.Version) + 1; // > 1: AI regeneration never overwrites it
            await _arango.UpsertVertexAsync("Ontology", ontology.Key, ontology);
            await RebuildGraphNodesAsync(productId.ToString(), ontology, ct);
            _logger.LogInformation("Ontology for product {ProductId} built from template by user {UserId}: {Summary}", productId, who.UserId, LogSafe.Clean(summary));
            return await ToGroundedGraphAsync(ontology);
        }
    }
}
