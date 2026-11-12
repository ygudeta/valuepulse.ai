using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Models.API.Semantic;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    // ---------------------------------------------------------------- request contracts

    public sealed class OntologySaveRequest
    {
        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("entities")] public List<OntologySaveEntity> Entities { get; set; } = new();
        [JsonPropertyName("edges")] public List<OntologySaveEdge> Edges { get; set; } = new();
    }

    public sealed class OntologySaveEntity
    {
        /// <summary>Existing entity key; for a new entity, any temporary key the client uses in edges.</summary>
        [JsonPropertyName("key")] public string? Key { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("type")] public string? Type { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
        [JsonPropertyName("symbol")] public string? Symbol { get; set; }
        [JsonPropertyName("color")] public string? Color { get; set; }
        [JsonPropertyName("attributes")] public List<OntologyEntityAttribute> Attributes { get; set; } = new();
    }

    public sealed class OntologySaveEdge
    {
        [JsonPropertyName("source")] public string? Source { get; set; }
        [JsonPropertyName("target")] public string? Target { get; set; }
        [JsonPropertyName("label")] public string? Label { get; set; }
        [JsonPropertyName("description")] public string? Description { get; set; }
    }

    public sealed class OntologyReviewRequest
    {
        [JsonPropertyName("version")] public int Version { get; set; }
        [JsonPropertyName("keys")] public List<string> Keys { get; set; } = new();
        [JsonPropertyName("reviewed")] public bool Reviewed { get; set; } = true;
    }

    public sealed class OntologyVersionRequest
    {
        [JsonPropertyName("version")] public int Version { get; set; }
    }

    /// <summary>A rejected ontology operation with a business-friendly message and an HTTP status.</summary>
    public sealed class OntologyEditException(int status, string message, object? details = null) : Exception(message)
    {
        public int Status { get; } = status;
        public object? Details { get; } = details;
    }

    /// <summary>
    /// Human-in-the-loop editing of an AI-generated ontology: edit, review and certify.
    /// The ontology document (<c>Ontology/ontology_{productId}</c>) is the source of truth; after every content
    /// change the normalized concept/property records are rebuilt from it so validation and SPARQL stay in sync.
    /// </summary>
    public sealed class OntologyEditService
    {
        private const int HistoryLimit = 200;
        private static readonly Regex VerbRx = new("[^A-Z0-9]+", RegexOptions.Compiled);

        private readonly ArangoGraphService _arango;
        private readonly OntologyPersistService _persist;
        private readonly IOntologyShaclService _shacl;
        private readonly AppDbContext _db;
        private readonly ICurrentUserContext _user;
        private readonly OntologyGrounding _grounding;
        private readonly ILogger<OntologyEditService> _logger;

        public OntologyEditService(
            ArangoGraphService arango,
            OntologyPersistService persist,
            IOntologyShaclService shacl,
            AppDbContext db,
            ICurrentUserContext user,
            OntologyGrounding grounding,
            ILogger<OntologyEditService> logger)
        {
            _grounding = grounding;
            _arango = arango;
            _persist = persist;
            _shacl = shacl;
            _db = db;
            _user = user;
            _logger = logger;
        }

        // ---------------------------------------------------------------- read model

        /// <summary>Maps the stored ontology to the API graph, including review and certification state.</summary>
        public static OntologyEntitiesGraph ToGraph(OntologyVertex ontology)
        {
            var content = ontology.Content;
            return new OntologyEntitiesGraph
            {
                Description = content.Description,
                Version = Math.Max(1, ontology.Version),
                Certification = new OntologyCertificationDto
                {
                    Status = ontology.Certification?.Status == "certified" ? "certified" : "draft",
                    By = ontology.Certification?.CertifiedBy,
                    At = ontology.Certification?.CertifiedAt,
                    Version = ontology.Certification?.CertifiedVersion,
                },
                History = (ontology.History ?? new())
                    .OrderByDescending(h => h.At)
                    .Take(50)
                    .Select(h => new OntologyChangeDto { At = h.At, By = h.By, Action = h.Action, Summary = h.Summary })
                    .ToList(),
                Entities = content.Entities?.Select(e => new OntologyEntityNode
                {
                    Key = e.Id,
                    Name = e.Name,
                    Description = e.Description,
                    Type = e.Type,
                    Symbol = e.Symbol,
                    Color = e.Color,
                    Attributes = e.KeyAttributes?.Select(a => new OntologyEntityAttribute
                    {
                        Name = a.Name,
                        Type = a.DataType,
                        Description = a.Description,
                        Column = a.Column
                    }).ToList() ?? new List<OntologyEntityAttribute>(),
                    Review = e.Review switch
                    {
                        { Edited: true } r => new OntologyEntityReviewDto { Status = "edited", By = r.EditedBy, At = r.EditedAt },
                        { Reviewed: true } r => new OntologyEntityReviewDto { Status = "reviewed", By = r.ReviewedBy, At = r.ReviewedAt },
                        _ => new OntologyEntityReviewDto { Status = "ai" },
                    },
                }).ToList() ?? new List<OntologyEntityNode>(),
                Edges = content.Relationships?.Select(r => new OntologyEdge
                {
                    Source = r.SourceEntityId,
                    Target = r.TargetEntityId,
                    Label = r.RelationshipVerb,
                    Description = r.Description
                }).ToList() ?? new List<OntologyEdge>()
            };
        }

        /// <summary>The API graph with each attribute's grounding (column / grounded) and the entity's available columns.</summary>
        public Task<OntologyEntitiesGraph> ToGroundedGraphAsync(OntologyVertex ontology) =>
            _grounding.DecorateAsync(ToGraph(ontology), ontology);

        // ---------------------------------------------------------------- edit

        public async Task<OntologyEntitiesGraph> SaveAsync(long productId, OntologySaveRequest request, CancellationToken ct = default)
        {
            var (ontology, who) = await LoadForChangeAsync(productId, request.Version, ct);
            var content = ontology.Content;
            var now = DateTime.UtcNow;

            // --- validate entities
            var problems = new List<string>();
            var incoming = request.Entities ?? new();
            if (incoming.Count == 0) problems.Add("An ontology needs at least one entity.");
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in incoming)
            {
                var name = Clean(e.Name);
                if (name.Length == 0) { problems.Add("Every entity needs a name."); continue; }
                if (name.Length > 80) problems.Add($"Entity name \"{name[..40]}…\" is too long (80 characters max).");
                if (!names.Add(name)) problems.Add($"There are two entities named \"{name}\".");
                var attrNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in e.Attributes ?? new())
                {
                    var an = Clean(a.Name);
                    if (an.Length == 0) problems.Add($"An attribute of \"{name}\" has no name.");
                    else if (!attrNames.Add(an)) problems.Add($"\"{name}\" has two attributes named \"{an}\".");
                }
            }

            // --- resolve keys: keep existing entities, mint keys for new ones
            var existingById = (content.Entities ?? new()).Where(e => e.Id != null).ToDictionary(e => e.Id, StringComparer.Ordinal);
            var keyMap = new Dictionary<string, string>(StringComparer.Ordinal); // client key -> stored key
            var usedKeys = new HashSet<string>(existingById.Keys, StringComparer.Ordinal);
            foreach (var e in incoming)
            {
                if (e.Key != null && existingById.ContainsKey(e.Key)) { keyMap[e.Key] = e.Key; continue; }
                var baseKey = $"products.ontology.data.{Kebab(Clean(e.Name))}";
                var key = $"{baseKey}.json";
                for (var i = 2; usedKeys.Contains(key); i++) key = $"{baseKey}-{i}.json";
                usedKeys.Add(key);
                if (e.Key != null) keyMap[e.Key] = key;
                e.Key = key;
                keyMap.TryAdd(key, key);
            }

            // --- validate edges
            var edges = new List<SemanticEdge>();
            var edgeSeen = new HashSet<string>(StringComparer.Ordinal);
            var oldEdgeIndex = (content.Relationships ?? new())
                .GroupBy(r => EdgeId(r.SourceEntityId, r.TargetEntityId, r.RelationshipVerb))
                .ToDictionary(g => g.Key, g => g.First());
            foreach (var r in request.Edges ?? new())
            {
                var verb = Verb(r.Label);
                if (r.Source == null || r.Target == null || !keyMap.TryGetValue(r.Source, out var src) || !keyMap.TryGetValue(r.Target, out var tgt))
                {
                    problems.Add("A relationship points to an entity that doesn't exist.");
                    continue;
                }
                if (verb.Length == 0) { problems.Add("Every relationship needs a name (for example HAS_ASSIGNMENT)."); continue; }
                var id = EdgeId(src, tgt, verb);
                if (!edgeSeen.Add(id)) continue; // ignore exact duplicates
                oldEdgeIndex.TryGetValue(id, out var old);
                edges.Add(new SemanticEdge
                {
                    SourceEntityId = src,
                    TargetEntityId = tgt,
                    RelationshipVerb = verb,
                    InverseVerb = old?.InverseVerb ?? "",
                    Description = Clean(r.Description),
                    Cardinality = old?.Cardinality ?? "N:1",
                });
            }

            if (problems.Count > 0)
                throw new OntologyEditException(StatusCodes.Status400BadRequest, problems.Distinct().First(), problems.Distinct().ToList());

            // --- build the new entity list, tracking what changed
            var typeColors = ontology.TypeColors ?? new();
            var changed = new List<string>();
            var added = new List<string>();
            var newEntities = new List<BusinessEntity>();
            var ungrounded = new List<string>();
            var columnsById = await _grounding.ColumnsByEntityAsync(existingById.Values);
            foreach (var e in incoming)
            {
                var key = e.Key!;
                existingById.TryGetValue(key, out var old);
                var type = Clean(e.Type).Length > 0 ? Clean(e.Type) : old?.Type ?? "Object";
                var entity = new BusinessEntity
                {
                    Id = key,
                    ShortId = old?.ShortId ?? Kebab(Clean(e.Name)),
                    Name = Clean(e.Name),
                    Description = Clean(e.Description),
                    Type = type,
                    Symbol = !string.IsNullOrWhiteSpace(e.Symbol) ? e.Symbol : old?.Symbol ?? "",
                    Color = !string.IsNullOrWhiteSpace(e.Color) ? e.Color
                        : old?.Color ?? (typeColors.TryGetValue(type, out var tc) ? tc : "oklch(70% 0.165 254.624)"),
                    MappedTableIds = old?.MappedTableIds ?? new(),
                    KeyAttributes = (e.Attributes ?? new()).Select(a => new EntityAttribute
                    {
                        Name = Clean(a.Name),
                        DataType = string.IsNullOrWhiteSpace(a.Type) ? "string" : a.Type.Trim(),
                        Description = Clean(a.Description),
                        Column = string.IsNullOrWhiteSpace(a.Column) ? null : a.Column.Trim(),
                    }).ToList(),
                    Review = old?.Review,
                };

                // Grounding: pin every attribute to the physical column it resolves to (null if none).
                columnsById.TryGetValue(key, out var cols);
                if (cols != null)
                    foreach (var a in entity.KeyAttributes)
                        a.Column = OntologyGrounding.Resolve(a.Name, a.Column, cols);

                var edgesNow = edges.Where(r => r.SourceEntityId == key || r.TargetEntityId == key).Select(r => EdgeId(r.SourceEntityId, r.TargetEntityId, r.RelationshipVerb) + "|" + r.Description).OrderBy(x => x);
                var edgesBefore = (content.Relationships ?? new()).Where(r => r.SourceEntityId == key || r.TargetEntityId == key).Select(r => EdgeId(r.SourceEntityId, r.TargetEntityId, r.RelationshipVerb) + "|" + (r.Description ?? "")).OrderBy(x => x);
                var isNew = old == null;
                var isChanged = isNew || Fingerprint(old!, cols) != Fingerprint(entity, cols) || !edgesNow.SequenceEqual(edgesBefore);
                if (isChanged && cols != null)
                {
                    // A human edit must not introduce (or keep) attributes with no data behind them.
                    // Untouched entities are left alone so fixing one entity is never blocked by another.
                    foreach (var a in entity.KeyAttributes.Where(a => a.Column == null))
                        ungrounded.Add($"\"{a.Name}\" on {entity.Name}");
                }
                if (isChanged)
                {
                    entity.Review = new EntityReview
                    {
                        Edited = true, EditedBy = who.Name, EditedAt = now,
                        Reviewed = true, ReviewedBy = who.Name, ReviewedById = who.Id, ReviewedAt = now,
                    };
                    (isNew ? added : changed).Add(entity.Name);
                }
                newEntities.Add(entity);
            }
            if (ungrounded.Count > 0)
                throw new OntologyEditException(StatusCodes.Status400BadRequest,
                    $"{List(ungrounded)} {(ungrounded.Count == 1 ? "doesn't" : "don't")} match any column of the source table. Choose a column for each attribute or remove it.",
                    new { ungrounded });

            var removed = existingById.Values.Where(o => !newEntities.Any(n => n.Id == o.Id)).Select(o => o.Name).ToList();
            var edgesAdded = edges.Count(r => !oldEdgeIndex.ContainsKey(EdgeId(r.SourceEntityId, r.TargetEntityId, r.RelationshipVerb)));
            var edgesRemoved = oldEdgeIndex.Keys.Count(id => !edges.Any(r => EdgeId(r.SourceEntityId, r.TargetEntityId, r.RelationshipVerb) == id));

            if (changed.Count == 0 && added.Count == 0 && removed.Count == 0 && edgesAdded == 0 && edgesRemoved == 0)
                return await ToGroundedGraphAsync(ontology); // nothing to save

            content.Entities = newEntities;
            content.Relationships = edges;

            var summary = Summarize(added, changed, removed, edgesAdded, edgesRemoved);
            Record(ontology, who, "edit", summary, now);
            if (ontology.Certification?.Status == "certified")
            {
                ontology.Certification.Status = "draft";
                Record(ontology, who, "uncertify", "Certification removed because the ontology was edited.", now);
            }
            ontology.Version = Math.Max(1, ontology.Version) + 1;

            await _arango.UpsertVertexAsync("Ontology", ontology.Key, ontology);
            await RebuildGraphNodesAsync(productId.ToString(), ontology, ct);
            _logger.LogInformation("Ontology for product {ProductId} edited by user {UserId}: {Summary}", productId, who.Id, summary);
            return await ToGroundedGraphAsync(ontology);
        }

        // ---------------------------------------------------------------- review

        public async Task<OntologyEntitiesGraph> ReviewAsync(long productId, OntologyReviewRequest request, CancellationToken ct = default)
        {
            var (ontology, who) = await LoadForChangeAsync(productId, request.Version, ct);
            var keys = new HashSet<string>(request.Keys ?? new(), StringComparer.Ordinal);
            var targets = ontology.Content.Entities.Where(e => keys.Contains(e.Id)).ToList();
            if (targets.Count == 0)
                throw new OntologyEditException(StatusCodes.Status400BadRequest, "Choose at least one entity to review.");

            if (request.Reviewed)
            {
                var blocked = new List<string>();
                foreach (var e in targets)
                    blocked.AddRange(OntologyGrounding.Ungrounded(e, await _grounding.ColumnsForAsync(e)).Select(a => $"\"{a}\" on {e.Name}"));
                if (blocked.Count > 0)
                    throw new OntologyEditException(StatusCodes.Status422UnprocessableEntity,
                        $"Can't mark as reviewed: {List(blocked)} {(blocked.Count == 1 ? "doesn't" : "don't")} match any column of the source table. Edit the entity to choose a column or remove the attribute.",
                        new { ungrounded = blocked });
            }

            var now = DateTime.UtcNow;
            var touched = new List<string>();
            foreach (var e in targets)
            {
                e.Review ??= new EntityReview();
                if (e.Review.Reviewed == request.Reviewed) continue;
                e.Review.Reviewed = request.Reviewed;
                e.Review.ReviewedBy = request.Reviewed ? who.Name : null;
                e.Review.ReviewedById = request.Reviewed ? who.Id : null;
                e.Review.ReviewedAt = request.Reviewed ? now : null;
                touched.Add(e.Name);
            }
            if (touched.Count == 0) return await ToGroundedGraphAsync(ontology);

            Record(ontology, who, request.Reviewed ? "review" : "unreview",
                (request.Reviewed ? "Marked reviewed: " : "Marked as not reviewed: ") + List(touched), now);
            if (!request.Reviewed && ontology.Certification?.Status == "certified")
            {
                ontology.Certification.Status = "draft";
                Record(ontology, who, "uncertify", "Certification removed because an entity was marked as not reviewed.", now);
            }
            ontology.Version = Math.Max(1, ontology.Version) + 1;
            await _arango.UpsertVertexAsync("Ontology", ontology.Key, ontology);
            return await ToGroundedGraphAsync(ontology);
        }

        // ---------------------------------------------------------------- certify

        public async Task<OntologyEntitiesGraph> CertifyAsync(long productId, OntologyVersionRequest request, CancellationToken ct = default)
        {
            var (ontology, who) = await LoadForChangeAsync(productId, request.Version, ct);
            if (ontology.Certification?.Status == "certified")
                return await ToGroundedGraphAsync(ontology);

            var pending = ontology.Content.Entities.Where(e => e.Review?.Reviewed != true).Select(e => e.Name).ToList();
            if (pending.Count > 0)
                throw new OntologyEditException(StatusCodes.Status409Conflict,
                    $"Review every entity before certifying. {pending.Count} still need review: {List(pending)}.",
                    new { pending });

            var ungrounded = new List<string>();
            foreach (var e in ontology.Content.Entities)
                ungrounded.AddRange(OntologyGrounding.Ungrounded(e, await _grounding.ColumnsForAsync(e)).Select(a => $"\"{a}\" on {e.Name}"));
            if (ungrounded.Count > 0)
                throw new OntologyEditException(StatusCodes.Status422UnprocessableEntity,
                    $"{ungrounded.Count} attribute(s) don't match any column of their source table: {List(ungrounded)}. Fix or remove them before certifying.",
                    new { ungrounded });

            // Make sure the normalized records match the document, then run the SHACL checks.
            await RebuildGraphNodesAsync(productId.ToString(), ontology, ct);
            ShaclValidationReport? report = null;
            try
            {
                report = await _shacl.ValidateAsync(productId.ToString());
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Ontology validation could not run for product {ProductId}; certifying without it.", productId);
            }
            var blocking = report?.Violations?
                .Where(v => !string.Equals(v.Severity, "Warning", StringComparison.OrdinalIgnoreCase)
                         && !string.Equals(v.Severity, "Info", StringComparison.OrdinalIgnoreCase))
                .ToList() ?? new();
            if (blocking.Count > 0)
                throw new OntologyEditException(StatusCodes.Status422UnprocessableEntity,
                    $"The ontology has {blocking.Count} validation problem(s). Fix them before certifying.",
                    new { violations = blocking.Take(20).Select(v => new { v.FocusNode, v.Path, v.Message, v.Severity }) });

            var now = DateTime.UtcNow;
            ontology.Version = Math.Max(1, ontology.Version) + 1;
            ontology.Certification = new OntologyCertification
            {
                Status = "certified",
                CertifiedBy = who.Name,
                CertifiedById = who.Id,
                CertifiedAt = now,
                CertifiedVersion = ontology.Version,
            };
            Record(ontology, who, "certify", $"Certified version {ontology.Version}.", now);
            await _arango.UpsertVertexAsync("Ontology", ontology.Key, ontology);
            return await ToGroundedGraphAsync(ontology);
        }

        public async Task<OntologyEntitiesGraph> UncertifyAsync(long productId, OntologyVersionRequest request, CancellationToken ct = default)
        {
            var (ontology, who) = await LoadForChangeAsync(productId, request.Version, ct);
            if (ontology.Certification?.Status != "certified")
                return await ToGroundedGraphAsync(ontology);
            ontology.Certification.Status = "draft";
            ontology.Version = Math.Max(1, ontology.Version) + 1;
            Record(ontology, who, "uncertify", "Returned to draft for changes.", DateTime.UtcNow);
            await _arango.UpsertVertexAsync("Ontology", ontology.Key, ontology);
            return await ToGroundedGraphAsync(ontology);
        }

        // ---------------------------------------------------------------- helpers

        private async Task<(OntologyVertex Ontology, (long Id, string Name) Who)> LoadForChangeAsync(long productId, int clientVersion, CancellationToken ct)
        {
            var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == _user.CompanyId, ct);
            if (product == null)
                throw new OntologyEditException(StatusCodes.Status404NotFound, "Product not found.");

            var ontology = await _arango.GetOntologyByProductIdAsync(productId.ToString());
            if (ontology?.Content == null)
                throw new OntologyEditException(StatusCodes.Status404NotFound, "This product has no ontology yet.");

            ontology.History ??= new();
            ontology.Content.Entities ??= new();
            ontology.Content.Relationships ??= new();
            var current = Math.Max(1, ontology.Version);
            if (clientVersion != current)
                throw new OntologyEditException(StatusCodes.Status409Conflict,
                    "Someone else changed this ontology while you were working. Reload to see the latest version.",
                    new { version = current });

            var name = await _db.Users.AsNoTracking().Where(u => u.Id == _user.UserId).Select(u => u.Name).FirstOrDefaultAsync(ct);
            return (ontology, (_user.UserId, name ?? $"User {_user.UserId}"));
        }

        /// <summary>Rebuilds OntologyConcept/OntologyProperty records from the document, keeping synonyms and keywords.</summary>
        private async Task RebuildGraphNodesAsync(string productId, OntologyVertex ontology, CancellationToken ct)
        {
            var existing = await _arango.GetOntologyConceptsByProductIdAsync(productId);
            var byLabel = existing.Where(c => c.Label != null).GroupBy(c => c.Label, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            var nameById = ontology.Content.Entities.ToDictionary(e => e.Id, e => e.Name, StringComparer.Ordinal);

            var result = new OntologyGenerationResult
            {
                Domain = ontology.Domain ?? ontology.Content.Domain ?? "General",
                BusinessDescription = ontology.Content.Description,
                TypeColors = ontology.TypeColors ?? new(),
                Concepts = ontology.Content.Entities.Select(e =>
                {
                    byLabel.TryGetValue(e.Name, out var prev);
                    return new DiscoveredConcept
                    {
                        Name = e.Name,
                        Description = e.Description,
                        Type = e.Type,
                        Symbol = e.Symbol,
                        Color = e.Color,
                        SourceTableIds = e.MappedTableIds ?? new(),
                        Attributes = e.KeyAttributes.Select(a => new DiscoveredAttribute { Name = a.Name, DataType = a.DataType, Description = a.Description, Column = a.Column }).ToList(),
                        Synonyms = prev?.Synonyms ?? new(),
                        Keywords = prev?.Keywords ?? new(),
                    };
                }).ToList(),
                Relationships = ontology.Content.Relationships
                    .Where(r => nameById.ContainsKey(r.SourceEntityId) && nameById.ContainsKey(r.TargetEntityId))
                    .Select(r => new DiscoveredRelationship
                    {
                        FromConcept = nameById[r.SourceEntityId],
                        ToConcept = nameById[r.TargetEntityId],
                        Verb = r.RelationshipVerb,
                        InverseType = r.InverseVerb,
                        Description = r.Description,
                        Cardinality = r.Cardinality,
                    }).ToList(),
            };
            try
            {
                await _persist.PersistGraphNodesAsync(productId, result);
            }
            catch (Exception ex)
            {
                // The document (what users see) is saved; a failed rebuild only affects validation/SPARQL until the next save.
                _logger.LogError(ex, "Rebuilding ontology graph records failed for product {ProductId}.", productId);
            }
        }

        private static void Record(OntologyVertex ontology, (long Id, string Name) who, string action, string summary, DateTime at)
        {
            ontology.History.Add(new OntologyChange { At = at, By = who.Name, ById = who.Id, Action = action, Summary = summary });
            if (ontology.History.Count > HistoryLimit)
                ontology.History.RemoveRange(0, ontology.History.Count - HistoryLimit);
        }

        private static string Summarize(List<string> added, List<string> changed, List<string> removed, int edgesAdded, int edgesRemoved)
        {
            var parts = new List<string>();
            if (added.Count > 0) parts.Add($"Added {List(added)}");
            if (changed.Count > 0) parts.Add($"Edited {List(changed)}");
            if (removed.Count > 0) parts.Add($"Removed {List(removed)}");
            if (edgesAdded > 0) parts.Add($"{edgesAdded} relationship(s) added");
            if (edgesRemoved > 0) parts.Add($"{edgesRemoved} relationship(s) removed");
            return string.Join("; ", parts) + ".";
        }

        private static string List(List<string> names) =>
            names.Count <= 3 ? string.Join(", ", names) : $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more";

        // Columns are compared as resolved, so pinning an already-matching column isn't an "edit"
        // but pointing an attribute at a different column is.
        private static string Fingerprint(BusinessEntity e, IReadOnlyList<ValuePulse.Backend.Models.Graph.ColumnVertex>? cols) => JsonSerializer.Serialize(new
        {
            e.Name, e.Type, Description = e.Description ?? "",
            A = e.KeyAttributes.Select(a => new
            {
                a.Name, a.DataType, Description = a.Description ?? "",
                Column = cols == null ? a.Column : OntologyGrounding.Resolve(a.Name, a.Column, cols),
            }),
        });

        private static string EdgeId(string s, string t, string v) => $"{s}\u0001{t}\u0001{v}";
        private static string Clean(string? s) => Regex.Replace(s ?? "", @"\s+", " ").Trim();
        private static string Verb(string? s) => VerbRx.Replace(Clean(s).ToUpperInvariant(), "_").Trim('_');
        private static string Kebab(string s)
        {
            var k = Regex.Replace(Regex.Replace(s, "([a-z0-9])([A-Z])", "$1-$2").ToLowerInvariant(), "[^a-z0-9]+", "-").Trim('-');
            return k.Length == 0 ? "entity" : k;
        }
    }
}
