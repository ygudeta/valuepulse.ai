using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Connectors.SqLGlot;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Models.DB;
using ValuePulse.Backend.Models.Graph;
using Valuepulse.Backend.Agents.Agents.Dashboard; // Ensure this is imported for ConnectionDB
using Valuepulse.Backend.Agents.Tools.Helpers;

namespace Valuepulse.Backend.Agents.Tools
{
    public class DataRelationshipDiscoveryTool : ITool
    {
        public string Name => "data_relationship_discovery_tool";
        public string Description => "Discovers table relationships using topology analysis, AI verification, and polyglot SQL probing.";
        public string GetParametersSchema() => @"{ ""scope_name"": ""The name of the scope being analyzed."" }";

        private readonly ParallelSqlExecutionTool _sqlExecutionTool;
        private readonly OpenAIService _openAIService;
        private readonly ILogger<DataRelationshipDiscoveryTool> _logger;

        public DataRelationshipDiscoveryTool(
            ParallelSqlExecutionTool sqlExecutionTool,
            OpenAIService openAIService,
            ILogger<DataRelationshipDiscoveryTool> logger)
        {
            _sqlExecutionTool = sqlExecutionTool;
            _openAIService = openAIService;
            _logger = logger;
        }

        public async Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var views = context.SemanticViews;
            if (views == null || views.Count < 2) return new List<Relationship>();

            // Resolve the SQL dialect once so every join/probe expression we emit is
            // quoted correctly for the target database (e.g. BigQuery needs backticks
            // around hyphenated project ids like `my-proj`).
            var dialect = SqlDialectMapper.MapPlatformToSqlDialectString(context.Connection?.PlatformName);

            // 1. TOPOLOGY CHECK
            // Identify if the tables are already connected to avoid redundant checks.
            var disjointSets = GetConnectedComponents(views);

            if (disjointSets.Count <= 1)
            {
                _logger.LogInformation("Topology Check: All tables are already connected. Skipping discovery.");
                return new List<Relationship>();
            }

            _logger.LogInformation($"Topology Check: Found {disjointSets.Count} disconnected islands. Initiating bridge discovery.");

            // 2. GENERATE HYBRID CANDIDATES
            // Combine FK metadata, broadened name heuristics, and semantic overlap.
            var candidates = await GenerateHybridCandidatesAsync(views, disjointSets);

            if (!candidates.Any())
            {
                _logger.LogWarning("No viable join candidates found between islands.");
                return new List<Relationship>();
            }

            // 3. AI REVIEW + AUGMENT (single deterministic call)
            // Validates heuristic/semantic candidates AND proposes additional joins heuristics missed.
            await context.ReportProgressAsync($"Reviewing {candidates.Count} candidates and augmenting with AI", "working", null);
            var candidateRelationships = await ReviewAndAugmentWithAiAsync(views, candidates);

            if (!candidateRelationships.Any()) return new List<Relationship>();

            // 4. SQL VALIDATION (Polyglot)
            await context.ReportProgressAsync($"Probing {candidateRelationships.Count} relationships in database", "working", null);
            var validatedRelationships = await ValidateWithSqlAsync(candidateRelationships, context, dialect);

            // 5. APPLY RESULTS TO IN-MEMORY OBJECTS
            // The Service will persist these changes to ArangoDB after this method returns.
            if (validatedRelationships.Any())
            {
                ApplyDiscoveredRelationships(views, validatedRelationships);

                var byConfidence = validatedRelationships
                    .GroupBy(r => r.Confidence ?? "unknown")
                    .OrderBy(g => g.Key, StringComparer.Ordinal)
                    .ToDictionary(g => g.Key, g => g.Count());
                _logger.LogInformation(
                    "Relationship discovery complete: {Total} relationships applied. Breakdown: {Breakdown}",
                    validatedRelationships.Count,
                    string.Join(", ", byConfidence.Select(kv => $"{kv.Key}={kv.Value}")));

                await context.ReportProgressAsync($"Verified {validatedRelationships.Count} new relationships.", "success", null);
            }
            else
            {
                await context.ReportProgressAsync("No valid relationships confirmed by SQL.", "success", null);
            }

            return validatedRelationships;
        }

        #region Step 1: Topology Logic

        private List<List<string>> GetConnectedComponents(List<SemanticViewVertex> views)
        {
            var parent = new Dictionary<string, string>();
            foreach (var v in views) parent[v.TableId] = v.TableId;

            string Find(string i)
            {
                if (parent[i] != i) parent[i] = Find(parent[i]);
                return parent[i];
            }

            void Union(string i, string j)
            {
                var rootI = Find(i);
                var rootJ = Find(j);
                if (rootI != rootJ) parent[rootI] = rootJ;
            }

            var viewIds = new HashSet<string>(views.Select(v => v.TableId));

            foreach (var view in views)
            {
                if (view.Relationships != null)
                {
                    foreach (var rel in view.Relationships)
                    {
                        if (viewIds.Contains(rel.TargetTableId))
                        {
                            Union(view.TableId, rel.TargetTableId);
                        }
                    }
                }
            }

            // Deterministic ordering: insert members in sorted TableId order, then sort
            // components by their first (smallest) member. HashSet/Dictionary<string>
            // otherwise enumerate in per-process-random order, which would shuffle
            // candidate ordering and downstream AI batch composition.
            var components = new Dictionary<string, List<string>>();
            foreach (var view in views.OrderBy(v => v.TableId, StringComparer.Ordinal))
            {
                var root = Find(view.TableId);
                if (!components.ContainsKey(root)) components[root] = new List<string>();
                components[root].Add(view.TableId);
            }

            return components
                .OrderBy(c => c.Value[0], StringComparer.Ordinal)
                .Select(c => c.Value)
                .ToList();
        }

        #endregion

        #region Step 2: Candidate Generation

        private async Task<List<RelationshipCandidate>> GenerateHybridCandidatesAsync(List<SemanticViewVertex> views, List<List<string>> islands)
        {
            var candidates = new List<RelationshipCandidate>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 1. Ground-truth FK metadata from the database
            var fkCandidates = GenerateFkCandidates(views);
            foreach (var c in fkCandidates)
            {
                if (TryAddCandidate(seen, c)) candidates.Add(c);
            }

            // 2. Broadened name + classification heuristics
            var heuristicCandidates = GenerateHeuristicCandidates(views, islands);
            foreach (var c in heuristicCandidates)
            {
                if (TryAddCandidate(seen, c)) candidates.Add(c);
            }

            // 3. Semantic overlap (business meaning, synonyms, classification) is intentionally
            // NOT pre-generated here. The previous broad pass produced a large low-precision
            // explosion (300+ pairs) that broke the single AI response budget and was largely
            // redundant with the AI proposer, which finds semantic joins directly from full
            // table context (ReviewAndAugmentWithAiAsync, TASK 2).

            candidates.Sort((a, b) => string.CompareOrdinal(GetCandidateKey(a), GetCandidateKey(b)));

            _logger.LogInformation(
                "Hybrid candidate generation: {Total} unique ({Fk} FK, {Heuristic} heuristic). Semantic joins deferred to AI proposer.",
                candidates.Count, fkCandidates.Count, heuristicCandidates.Count);

            return candidates;
        }

        private List<RelationshipCandidate> GenerateFkCandidates(List<SemanticViewVertex> views)
        {
            var candidates = new List<RelationshipCandidate>();
            foreach (var view in views)
            {
                if (view.Columns == null) continue;
                foreach (var col in view.Columns)
                {
                    if (!col.IsForeignKey) continue;
                    if (string.IsNullOrWhiteSpace(col.ReferencedTable) || string.IsNullOrWhiteSpace(col.ReferencedColumn)) continue;

                    var targetView = views.FirstOrDefault(v =>
                        !string.IsNullOrWhiteSpace(v.Provenance?.SourceTable) &&
                        v.Provenance.SourceTable.Equals(col.ReferencedTable, StringComparison.OrdinalIgnoreCase));

                    if (targetView == null) continue;

                    var targetCol = targetView.Columns?.FirstOrDefault(c =>
                        c.Name.Equals(col.ReferencedColumn, StringComparison.OrdinalIgnoreCase));

                    if (targetCol == null) continue;

                    candidates.Add(new RelationshipCandidate
                    {
                        SourceView = view,
                        SourceCol = col,
                        TargetView = targetView,
                        TargetCol = targetCol,
                        DiscoveryMethod = "fk"
                    });
                }
            }
            return candidates;
        }

        private List<RelationshipCandidate> GenerateHeuristicCandidates(List<SemanticViewVertex> views, List<List<string>> islands)
        {
            var candidates = new List<RelationshipCandidate>();
            for (int i = 0; i < islands.Count; i++)
            {
                for (int j = i + 1; j < islands.Count; j++)
                {
                    foreach (var tableIdA in islands[i])
                    {
                        var viewA = views.First(v => v.TableId == tableIdA);
                        foreach (var tableIdB in islands[j])
                        {
                            var viewB = views.First(v => v.TableId == tableIdB);
                            candidates.AddRange(FindHeuristicColumnMatches(viewA, viewB));
                        }
                    }
                }
            }
            return candidates;
        }

        private List<RelationshipCandidate> GenerateSemanticCandidates(List<SemanticViewVertex> views, List<List<string>> islands)
        {
            var candidates = new List<RelationshipCandidate>();
            for (int i = 0; i < islands.Count; i++)
            {
                for (int j = i + 1; j < islands.Count; j++)
                {
                    foreach (var tableIdA in islands[i])
                    {
                        var viewA = views.First(v => v.TableId == tableIdA);
                        foreach (var tableIdB in islands[j])
                        {
                            var viewB = views.First(v => v.TableId == tableIdB);
                            candidates.AddRange(FindSemanticColumnMatches(viewA, viewB));
                        }
                    }
                }
            }
            return candidates;
        }

        private List<RelationshipCandidate> FindHeuristicColumnMatches(SemanticViewVertex source, SemanticViewVertex target)
        {
            var matches = new List<RelationshipCandidate>();
            foreach (var sCol in source.Columns)
            {
                if (!IsIdentifierColumn(sCol)) continue;

                foreach (var tCol in target.Columns)
                {
                    if (!IsIdentifierColumn(tCol)) continue;
                    if (!AreDataTypesCompatible(sCol.DataType, tCol.DataType)) continue;
                    if (!AreClassificationsCompatible(sCol, tCol)) continue;
                    if (!IsNameHeuristicMatch(sCol.Name, tCol.Name)) continue;

                    var (srcView, srcCol, tgtView, tgtCol) =
                        string.CompareOrdinal(source.TableId, target.TableId) <= 0
                            ? (source, sCol, target, tCol)
                            : (target, tCol, source, sCol);

                    matches.Add(new RelationshipCandidate
                    {
                        SourceView = srcView,
                        TargetView = tgtView,
                        SourceCol = srcCol,
                        TargetCol = tgtCol,
                        DiscoveryMethod = "heuristic"
                    });
                }
            }
            return matches;
        }

        private List<RelationshipCandidate> FindSemanticColumnMatches(SemanticViewVertex source, SemanticViewVertex target)
        {
            var matches = new List<RelationshipCandidate>();
            foreach (var sCol in source.Columns)
            {
                if (!IsIdentifierColumn(sCol)) continue;

                foreach (var tCol in target.Columns)
                {
                    if (!IsIdentifierColumn(tCol)) continue;
                    if (!AreDataTypesCompatible(sCol.DataType, tCol.DataType)) continue;
                    if (!AreClassificationsCompatible(sCol, tCol)) continue;

                    // Skip if it already matched by name heuristic
                    if (IsNameHeuristicMatch(sCol.Name, tCol.Name)) continue;

                    // Keep only if there is semantic overlap beyond the name
                    if (!HasSemanticOverlap(sCol, tCol)) continue;

                    var (srcView, srcCol, tgtView, tgtCol) =
                        string.CompareOrdinal(source.TableId, target.TableId) <= 0
                            ? (source, sCol, target, tCol)
                            : (target, tCol, source, sCol);

                    matches.Add(new RelationshipCandidate
                    {
                        SourceView = srcView,
                        TargetView = tgtView,
                        SourceCol = srcCol,
                        TargetCol = tgtCol,
                        DiscoveryMethod = "semantic"
                    });
                }
            }
            return matches;
        }

        internal bool IsIdentifierColumn(ColumnVertex col)
        {
            if (col.Classification?.CategoryKey?.Equals("identifiers", StringComparison.OrdinalIgnoreCase) == true) return true;
            if (col.SemanticProfile?.PrimaryRole?.Equals("Identifier", StringComparison.OrdinalIgnoreCase) == true) return true;
            if (col.BusinessRole?.Equals("Identifier", StringComparison.OrdinalIgnoreCase) == true) return true;

            var name = col.Name.ToLowerInvariant();
            if (name.EndsWith("id") || name.EndsWith("_key") || name.EndsWith("_pk") || name.EndsWith("_fk") ||
                name.EndsWith("uuid") || name.EndsWith("code") || name.EndsWith("ref") || name.EndsWith("number") ||
                name.EndsWith("no") || name.EndsWith("num") || name.EndsWith("identifier"))
            {
                return true;
            }
            return false;
        }

        internal bool IsNameHeuristicMatch(string nameA, string nameB)
        {
            var a = nameA.ToLowerInvariant().Trim('_', ' ');
            var b = nameB.ToLowerInvariant().Trim('_', ' ');
            if (a == b) return true;

            var coreA = StripIdentifierSuffix(a);
            var coreB = StripIdentifierSuffix(b);
            return !string.IsNullOrEmpty(coreA) && coreA == coreB;
        }

        private static readonly string[] IdentifierSuffixes = new[]
        {
            "_id", "_key", "_pk", "_fk", "_uuid", "_code", "_ref", "_number", "_no", "_num", "_identifier",
            "id", "key", "pk", "fk", "uuid", "code", "ref", "number", "no", "num", "identifier"
        };

        private string StripIdentifierSuffix(string name)
        {
            foreach (var suffix in IdentifierSuffixes)
            {
                if (name.EndsWith(suffix))
                    return name.Substring(0, name.Length - suffix.Length).TrimEnd('_');
            }
            return name;
        }

        internal bool HasSemanticOverlap(ColumnVertex a, ColumnVertex b)
        {
            if (!string.IsNullOrWhiteSpace(a.Classification?.AttributeKey) &&
                !string.IsNullOrWhiteSpace(b.Classification?.AttributeKey) &&
                a.Classification.AttributeKey.Equals(b.Classification.AttributeKey, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(a.BusinessMeaning) &&
                !string.IsNullOrWhiteSpace(b.BusinessMeaning) &&
                a.BusinessMeaning.Equals(b.BusinessMeaning, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!string.IsNullOrWhiteSpace(a.SemanticProfile?.DisplayName) &&
                !string.IsNullOrWhiteSpace(b.SemanticProfile?.DisplayName) &&
                a.SemanticProfile.DisplayName.Equals(b.SemanticProfile.DisplayName, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (a.SemanticProfile?.Synonyms != null && b.SemanticProfile?.Synonyms != null)
            {
                var synonymsA = a.SemanticProfile.Synonyms
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s!.ToLowerInvariant())
                    .ToHashSet();
                var synonymsB = b.SemanticProfile.Synonyms
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Select(s => s!.ToLowerInvariant())
                    .ToHashSet();
                if (synonymsA.Overlaps(synonymsB)) return true;
            }

            return false;
        }

        private bool TryAddCandidate(HashSet<string> seen, RelationshipCandidate c)
        {
            // Row-lineage columns (LastEditedBy, CreatedBy, ValidFrom...) are never a business join between two tables:
            // two tables sharing "LastEditedBy" only share the person who edited them. A declared FK from one to the
            // people table (Order.LastEditedBy -> Person.PersonId) is kept: it is a real "edited by" link.
            var srcAudit = IsAuditColumn(c.SourceCol?.Name);
            var tgtAudit = IsAuditColumn(c.TargetCol?.Name);
            if (srcAudit && tgtAudit) return false;
            if ((srcAudit || tgtAudit) && !string.Equals(c.DiscoveryMethod, "fk", StringComparison.OrdinalIgnoreCase)) return false;
            var key = GetCandidateKey(c);
            return seen.Add(key);
        }

        private static readonly System.Text.RegularExpressions.Regex AuditColumn = new(
            @"^(last_?)?(edited|created|modified|updated|changed|inserted|deleted)_?(by|by_?id|user(_?id)?)$|^valid_?(from|to)$|^(sys)?(start|end)_?time$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled);

        internal static bool IsAuditColumn(string column) => !string.IsNullOrWhiteSpace(column) && AuditColumn.IsMatch(column.Trim('"', '`', '[', ']'));

        private string GetCandidateKey(RelationshipCandidate c)
        {
            var a = $"{c.SourceView.TableId}.{c.SourceCol.Name}";
            var b = $"{c.TargetView.TableId}.{c.TargetCol.Name}";
            return string.CompareOrdinal(a, b) <= 0 ? $"{a}|{b}" : $"{b}|{a}";
        }

        internal bool AreDataTypesCompatible(string typeA, string typeB)
        {
            typeA = typeA?.ToLowerInvariant() ?? "";
            typeB = typeB?.ToLowerInvariant() ?? "";
            if (typeA.Contains("int") && typeB.Contains("int")) return true;
            if (typeA.Contains("uuid") && typeB.Contains("uuid")) return true;
            if ((typeA.Contains("char") || typeA.Contains("text")) && (typeB.Contains("char") || typeB.Contains("text"))) return true;
            return typeA == typeB;
        }

        internal bool AreClassificationsCompatible(ColumnVertex a, ColumnVertex b)
        {
            if (a.Classification == null || b.Classification == null) return true;
            var catA = a.Classification.CategoryKey;
            var catB = b.Classification.CategoryKey;

            // Avoid joining "Date" with "User ID" even if both are ints
            if (catA != catB && catA != "identifiers" && catB != "identifiers") return false;

            return true;
        }

        #endregion

        #region Step 3: AI Verification

        private static readonly JsonSerializerOptions PromptJsonOpts = new JsonSerializerOptions
        {
            WriteIndented = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        private async Task<List<Relationship>> ReviewAndAugmentWithAiAsync(
            List<SemanticViewVertex> views,
            List<RelationshipCandidate> candidates)
        {
            var relationships = new List<Relationship>();
            var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // FK candidates are ground-truth metadata — bypass the AI gate entirely.
            foreach (var c in candidates.Where(c => c.DiscoveryMethod == "fk"))
            {
                if (seenKeys.Add(GetCandidateKey(c)))
                    relationships.Add(CreateRelationshipObject(c, "Inferred - FK", "Foreign key metadata"));
            }

            // Non-FK candidates require AI judgement.
            var aiCandidates = candidates.Where(c => c.DiscoveryMethod != "fk").ToList();

            AiReviewResponse review;
            try
            {
                var prompt = BuildReviewAndAugmentPrompt(views, aiCandidates);
                var response = await _openAIService.GetChatCompletionDeterministicForComponentAsync(prompt, "data-relationship-discovery-tool");
                review = ParseReviewResponse(response);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "AI review/augment call failed; fail-open {Count} non-FK candidates.", aiCandidates.Count);
                foreach (var c in aiCandidates)
                {
                    if (seenKeys.Add(GetCandidateKey(c)))
                        relationships.Add(CreateRelationshipObject(c, "Unverified - AI skipped", "AI call exception"));
                }
                return relationships;
            }

            if (review == null)
            {
                // Unparseable response — fail-open the heuristic/semantic candidates.
                _logger.LogWarning("AI review response unparseable; fail-open {Count} non-FK candidates.", aiCandidates.Count);
                foreach (var c in aiCandidates)
                {
                    if (seenKeys.Add(GetCandidateKey(c)))
                        relationships.Add(CreateRelationshipObject(c, "Unverified - AI skipped", "AI response unparseable"));
                }
                return relationships;
            }

            // TASK 1: validate non-FK candidates by index.
            for (int i = 0; i < aiCandidates.Count; i++)
            {
                var cand = aiCandidates[i];
                var verdict = review.Verdicts.FirstOrDefault(v => v.Index == i);
                if (verdict == null)
                {
                    // Omitted — fail-open rather than silently reject.
                    if (seenKeys.Add(GetCandidateKey(cand)))
                        relationships.Add(CreateRelationshipObject(cand, "Unverified - AI skipped", "AI omitted item"));
                }
                else if (verdict.IsValid)
                {
                    if (seenKeys.Add(GetCandidateKey(cand)))
                        relationships.Add(CreateRelationshipObject(cand, "Inferred - AI Verified", verdict.Reasoning));
                }
                // Explicit isValid:false is the only legitimate drop — do nothing.
            }

            // TASK 2: add AI-proposed extra joins (guardrail: must resolve to real tables/columns).
            var extraAdded = 0;
            var extraRejected = 0;
            foreach (var extra in review.ExtraJoins)
            {
                var resolved = TryResolveExtraJoin(extra, views);
                if (resolved == null)
                {
                    extraRejected++;
                    continue;
                }
                if (seenKeys.Add(GetCandidateKey(resolved)))
                {
                    relationships.Add(CreateRelationshipObject(resolved, "Inferred - AI Proposed", extra.Reasoning));
                    extraAdded++;
                }
            }

            _logger.LogInformation(
                "AI review/augment: {NonFk} non-FK candidates judged, {ExtraAdded} extra joins added, {ExtraRejected} rejected (unresolvable/dup).",
                aiCandidates.Count, extraAdded, extraRejected);

            return relationships;
        }

        private RelationshipCandidate TryResolveExtraJoin(AiExtraJoin extra, List<SemanticViewVertex> views)
        {
            var srcView = FindViewByName(views, extra.SourceTable);
            var tgtView = FindViewByName(views, extra.TargetTable);
            if (srcView == null || tgtView == null || srcView.TableId == tgtView.TableId) return null;

            var srcCol = srcView.Columns?.FirstOrDefault(c => string.Equals(c.Name, extra.SourceColumn, StringComparison.OrdinalIgnoreCase));
            var tgtCol = tgtView.Columns?.FirstOrDefault(c => string.Equals(c.Name, extra.TargetColumn, StringComparison.OrdinalIgnoreCase));
            if (IsAuditColumn(srcCol?.Name) || IsAuditColumn(tgtCol?.Name)) return null; // lineage columns are never a business join
            if (srcCol == null || tgtCol == null) return null;

            // Normalize direction so the same pair is stable regardless of how the AI ordered it.
            var (sv, sc, tv, tc) = string.CompareOrdinal(srcView.TableId, tgtView.TableId) <= 0
                ? (srcView, srcCol, tgtView, tgtCol)
                : (tgtView, tgtCol, srcView, srcCol);

            return new RelationshipCandidate
            {
                SourceView = sv,
                SourceCol = sc,
                TargetView = tv,
                TargetCol = tc,
                DiscoveryMethod = "ai-proposed"
            };
        }

        private SemanticViewVertex FindViewByName(List<SemanticViewVertex> views, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return null;
            return views.FirstOrDefault(v => string.Equals(v.Provenance?.SourceTable, name, StringComparison.OrdinalIgnoreCase))
                ?? views.FirstOrDefault(v => string.Equals(v.Label, name, StringComparison.OrdinalIgnoreCase))
                ?? views.FirstOrDefault(v => name.Contains('.') && v.Provenance?.SourceTable != null
                    && v.Provenance.SourceTable.EndsWith("." + name, StringComparison.OrdinalIgnoreCase));
        }

        private string BuildReviewAndAugmentPrompt(List<SemanticViewVertex> views, List<RelationshipCandidate> aiCandidates)
        {
            var tables = views.Select(v => new
            {
                name = v.Provenance?.SourceTable ?? v.TableId,
                label = v.Label,
                description = v.Description,
                rowGranularity = v.RowGranularity,
                columns = (v.Columns ?? new List<ColumnVertex>()).Select(c => new
                {
                    name = c.Name,
                    dataType = c.DataType,
                    businessRole = c.BusinessRole,
                    businessMeaning = c.BusinessMeaning,
                    category = c.Classification?.CategoryKey,
                    isForeignKey = c.IsForeignKey
                })
            });

            var candidates = aiCandidates.Select((c, i) => new
            {
                index = i,
                sourceTable = c.SourceView.Provenance?.SourceTable ?? c.SourceView.TableId,
                sourceColumn = c.SourceCol.Name,
                targetTable = c.TargetView.Provenance?.SourceTable ?? c.TargetView.TableId,
                targetColumn = c.TargetCol.Name
            });

            var tablesJson = JsonSerializer.Serialize(tables, PromptJsonOpts);
            var candidatesJson = JsonSerializer.Serialize(candidates, PromptJsonOpts);

            return $@"You are a Senior Database Architect. Map how the tables in this dataset connect to each other.

TABLES (with their columns):
{tablesJson}

CANDIDATE JOINS already found by automated name-matching heuristics (may contain false positives):
{candidatesJson}

Do TWO things:

TASK 1 - Validate each candidate:
For every candidate (by its index), decide if it is a GENUINE foreign-key / join relationship. A valid join requires semantic fit (both columns reference the same business entity, e.g. Flight, Aircraft, Crew) and referential intent (one side is a key the other points to).
REJECT coincidental matches: unrelated 'id' columns that merely share a name, status/type codes, dates or timestamps from different processes, sequence numbers.

TASK 2 - Propose ADDITIONAL joins:
List OTHER valid joins between these tables that are NOT already in the candidate list.
Rules:
- Use EXACT column names that appear in the TABLES above. Do NOT invent column names.
- Only propose joins you are confident are real referential links.
- Prefer sourceColumn = the foreign-key (many) side, targetColumn = the primary-key (one) side.

Output ONLY this JSON shape. No markdown, no code fences, no commentary:
{{
  ""verdicts"": [
    {{ ""index"": 0, ""isValid"": true, ""reasoning"": ""..."" }}
  ],
  ""extraJoins"": [
    {{ ""sourceTable"": ""..."", ""sourceColumn"": ""..."", ""targetTable"": ""..."", ""targetColumn"": ""..."", ""reasoning"": ""..."" }}
  ]
}}";
        }

        private static object BuildTableContext(SemanticViewVertex view)
        {
            return new
            {
                physicalName = view.Provenance?.SourceTable,
                label = view.Label,
                description = view.Description,
                rowGranularity = view.RowGranularity
            };
        }

        private static object BuildColumnContext(ColumnVertex col)
        {
            return new
            {
                name = col.Name,
                dataType = col.DataType,
                description = col.Description,
                comment = col.Comment,
                businessRole = col.BusinessRole,
                businessMeaning = col.BusinessMeaning,
                semanticProfile = col.SemanticProfile == null ? null : new
                {
                    displayName = col.SemanticProfile.DisplayName,
                    description = col.SemanticProfile.Description,
                    primaryRole = col.SemanticProfile.PrimaryRole,
                    synonyms = col.SemanticProfile.Synonyms
                },
                classification = col.Classification == null ? null : new
                {
                    category = col.Classification.CategoryKey,
                    attribute = col.Classification.AttributeKey
                }
            };
        }

        private AiReviewResponse ParseReviewResponse(string json)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(json)) return null;
                json = json.Replace("```json", "").Replace("```", "").Trim();
                // Tolerate a leading array/object and trailing prose by extracting the outermost JSON object.
                var start = json.IndexOf('{');
                var end = json.LastIndexOf('}');
                if (start >= 0 && end > start)
                    json = json.Substring(start, end - start + 1);
                return JsonSerializer.Deserialize<AiReviewResponse>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                       ?? new AiReviewResponse();
            }
            catch
            {
                return null;
            }
        }

        private Relationship CreateRelationshipObject(RelationshipCandidate c, string confidence, string desc)
        {
            // 1. Determine Display Names (Human Friendly)
            // Use the Semantic Label if available (e.g., "Customers"), otherwise the physical name (e.g., "TPCH_SF1.CUSTOMER")
            var sourceDisplayName = !string.IsNullOrWhiteSpace(c.SourceView.Label)
                ? c.SourceView.Label
                : (c.SourceView.Provenance?.SourceTable ?? "Source");

            var targetDisplayName = !string.IsNullOrWhiteSpace(c.TargetView.Label)
                ? c.TargetView.Label
                : (c.TargetView.Provenance?.SourceTable ?? "Target");

            // 2. Determine SQL Names (Technical)
            // NOTE: the JoinExpression is intentionally kept UNQUOTED — it is the logical
            // representation used for lookups (FindViewByTableReference matches against the
            // unquoted Provenance.SourceTable) and display. Dialect-correct quoting is applied
            // only when this expression is rendered into executable SQL (see ValidateWithSqlAsync).
            var sourceTableSql = c.SourceView.Provenance?.SourceTable ?? c.SourceView.TableId;
            var targetTableSql = c.TargetView.Provenance?.SourceTable ?? c.TargetView.TableId;

            // 3. Construct the Human-Friendly Title
            // Result: "Supplier (S_NATIONKEY) ↔ Nation (N_NATIONKEY)"
            var friendlyName = $"{sourceDisplayName} ({c.SourceCol.Name}) ↔ {targetDisplayName} ({c.TargetCol.Name})";

            // 4. Construct the SQL Expression
            // Result: "LEFT JOIN nation ON supplier.S_NATIONKEY = nation.N_NATIONKEY"
            var sqlExpression = $"LEFT JOIN {targetTableSql} ON {sourceTableSql}.{c.SourceCol.Name} = {targetTableSql}.{c.TargetCol.Name}";

            _logger.LogInformation(
                "[REL-DIAG] Candidate source label='{SourceLabel}', provenance='{SourceProvenance}', tableId='{SourceTableId}'",
                c.SourceView.Label,
                c.SourceView.Provenance?.SourceTable,
                c.SourceView.TableId);
            _logger.LogInformation(
                "[REL-DIAG] Candidate target label='{TargetLabel}', provenance='{TargetProvenance}', tableId='{TargetTableId}'",
                c.TargetView.Label,
                c.TargetView.Provenance?.SourceTable,
                c.TargetView.TableId);
            _logger.LogInformation("[REL-DIAG] Candidate relationship name='{RelationshipName}'", friendlyName);
            _logger.LogInformation("[REL-DIAG] Candidate join expression='{JoinExpression}'", sqlExpression);

            return new Relationship
            {
                Name = friendlyName,
                TargetTableId = c.TargetView.TableId,
                JoinExpression = sqlExpression,
                Confidence = confidence,
                Description = desc  
            };
        }

        #endregion

        #region Step 4: Polyglot SQL Validation

        private async Task<List<Relationship>> ValidateWithSqlAsync(List<Relationship> candidates, OrchestrationContext context, string dialect)
        {
            // Attach a stable correlation key to each candidate so we can match SQL results
            // back robustly (display Names can collide; CorrelationId cannot within a run).
            var annotated = candidates.Select(c => new { Rel = c, Key = Guid.NewGuid().ToString() }).ToList();
            var payloads = new List<SqlGenerationPayload>();

            foreach (var item in annotated)
            {
                var rel = item.Rel;
                var parts = rel.JoinExpression.Split(new[] { " ON " }, StringSplitOptions.None);
                if (parts.Length < 2)
                {
                    _logger.LogWarning("Skipping SQL probe for '{Name}': unparseable JoinExpression.", rel.Name);
                    continue;
                }

                var targetTable = parts[0].Replace("LEFT JOIN", "").Trim();
                var onClause = parts[1];
                var onSides = onClause.Split('=');
                if (onSides.Length < 2)
                {
                    _logger.LogWarning("Skipping SQL probe for '{Name}': unparseable ON clause.", rel.Name);
                    continue;
                }

                var leftOperand = onSides[0].Trim();
                var rightOperand = onSides[1].Trim();

                var sourceTableQuoted = SqlIdentifierHelper.QuoteFullNameFromDottedString(ExtractTableName(leftOperand), dialect);
                var targetTableQuoted = SqlIdentifierHelper.QuoteFullNameFromDottedString(targetTable, dialect);
                var sourceColQuoted = SqlIdentifierHelper.FormatColumnIdentifier(ExtractColumnName(leftOperand), dialect);
                var targetColQuoted = SqlIdentifierHelper.FormatColumnIdentifier(ExtractColumnName(rightOperand), dialect);

                var sqlProbe = SqlProbeBuilder.BuildRelationshipValidationProbe(
                    sourceTableQuoted,
                    targetTableQuoted,
                    sourceColQuoted,
                    targetColQuoted,
                    dialect);

                payloads.Add(new SqlGenerationPayload
                {
                    SuggestionTitle = rel.Name,
                    Sql = sqlProbe,
                    Description = "Relationship Validation Probe",
                    CorrelationId = item.Key
                });
            }

            // No probes could be built: return candidates unchanged (never drop them).
            if (!payloads.Any()) return candidates;

            var results = await _sqlExecutionTool.ExecuteAsync(new Dictionary<string, object>
            {
                { "queries", payloads }
            }, context) as List<ExecutedQueryContext>;

            var outcomesByKey = new Dictionary<string, ExecutedQueryContext>(StringComparer.Ordinal);
            if (results != null)
            {
                foreach (var res in results)
                {
                    if (res?.CorrelationId != null && !outcomesByKey.ContainsKey(res.CorrelationId))
                        outcomesByKey[res.CorrelationId] = res;
                }
            }

            var sqlVerified = 0;
            var sqlZeroRow = 0;
            var probeFailed = 0;

            foreach (var item in annotated)
            {
                if (!outcomesByKey.TryGetValue(item.Key, out var res) || res?.QueryResult == null)
                {
                    // No outcome (probe never built / result missing): keep incoming confidence.
                    continue;
                }

                var qr = res.QueryResult;
                if (qr.Success && qr.Output?.Rows?.Data?.Count > 0)
                {
                    item.Rel.Confidence = "Verified";
                    sqlVerified++;
                }
                else if (qr.Success)
                {
                    // Zero overlapping rows: structurally plausible (empty/filtered data). Keep incoming confidence.
                    sqlZeroRow++;
                }
                else
                {
                    // Transient failure (timeout/error). Downgrade label but KEEP the relationship.
                    item.Rel.Confidence = "Unverified - probe failed";
                    _logger.LogWarning("SQL probe failed for '{Name}': {Error}", item.Rel.Name, qr.ErrorMessage);
                    probeFailed++;
                }
            }

            _logger.LogInformation(
                "SQL validation: {Verified} verified, {ZeroRow} zero-row, {Failed} probe-failed, {Total} total (none dropped).",
                sqlVerified, sqlZeroRow, probeFailed, candidates.Count);

            return candidates;
        }

        #endregion

        #region Step 5: State Application

        public void ApplyDiscoveredRelationships(List<SemanticViewVertex> views, List<Relationship> newRelationships)
        {
            foreach (var rel in newRelationships)
            {
                if (!TryParseJoinExpression(rel.JoinExpression, out var sourceTableName, out var sourceOperand, out var targetOperand))
                    continue;

                var sourceView = FindViewByTableReference(views, sourceTableName);
                var targetView = FindViewByTargetReference(views, rel.TargetTableId, targetOperand);

                if (sourceView != null)
                {
                    sourceView.Relationships ??= new List<Relationship>();
                    if (!sourceView.Relationships.Any(r => r.TargetTableId == rel.TargetTableId && r.JoinExpression == rel.JoinExpression))
                    {
                        sourceView.Relationships.Add(rel);
                    }
                }

                if (sourceView != null && targetView != null)
                {
                    targetView.Relationships ??= new List<Relationship>();
                    var reverseRelationship = CreateReverseRelationship(sourceView, targetView, rel, sourceOperand, targetOperand);
                    if (!targetView.Relationships.Any(r => r.TargetTableId == reverseRelationship.TargetTableId && r.JoinExpression == reverseRelationship.JoinExpression))
                    {
                        targetView.Relationships.Add(reverseRelationship);
                    }
                }
            }
        }

        private SemanticViewVertex FindViewByTableReference(List<SemanticViewVertex> views, string tableReference)
        {
            return views.FirstOrDefault(v =>
                (v.Provenance?.SourceTable != null && v.Provenance.SourceTable.Equals(tableReference, StringComparison.OrdinalIgnoreCase)) ||
                v.TableId.Equals(tableReference, StringComparison.OrdinalIgnoreCase));
        }

        private SemanticViewVertex FindViewByTargetReference(List<SemanticViewVertex> views, string targetTableId, string targetOperand)
        {
            var targetTableName = ExtractTableName(targetOperand);
            return views.FirstOrDefault(v =>
                v.TableId.Equals(targetTableId, StringComparison.OrdinalIgnoreCase) ||
                (v.Provenance?.SourceTable != null && v.Provenance.SourceTable.Equals(targetTableName, StringComparison.OrdinalIgnoreCase)));
        }

        private bool TryParseJoinExpression(string joinExpression, out string sourceTableName, out string sourceOperand, out string targetOperand)
        {
            sourceTableName = null;
            sourceOperand = null;
            targetOperand = null;

            var parts = joinExpression?.Split(new[] { " ON " }, StringSplitOptions.None);
            if (parts == null || parts.Length < 2) return false;

            var condition = parts[1];
            var sides = condition.Split('=');
            if (sides.Length < 2) return false;

            sourceOperand = sides[0].Trim();
            targetOperand = sides[1].Trim();
            sourceTableName = ExtractTableName(sourceOperand);

            return !string.IsNullOrWhiteSpace(sourceTableName);
        }

        private string ExtractTableName(string operand)
        {
            if (string.IsNullOrWhiteSpace(operand) || !operand.Contains(".")) return operand?.Trim();
            return operand.Substring(0, operand.LastIndexOf('.')).Trim();
        }

        private string ExtractColumnName(string operand)
        {
            if (string.IsNullOrWhiteSpace(operand) || !operand.Contains(".")) return operand?.Trim();
            return operand.Substring(operand.LastIndexOf('.') + 1).Trim();
        }

        private Relationship CreateReverseRelationship(
            SemanticViewVertex sourceView,
            SemanticViewVertex targetView,
            Relationship original,
            string sourceOperand,
            string targetOperand)
        {
            var sourceDisplayName = !string.IsNullOrWhiteSpace(sourceView.Label)
                ? sourceView.Label
                : (sourceView.Provenance?.SourceTable ?? sourceView.TableId);
            var targetDisplayName = !string.IsNullOrWhiteSpace(targetView.Label)
                ? targetView.Label
                : (targetView.Provenance?.SourceTable ?? targetView.TableId);

            // JoinExpression stays UNQUOTED (logical form); quoting happens only at SQL render time.
            var sourceTableSql = sourceView.Provenance?.SourceTable ?? sourceView.TableId;
            var targetTableSql = targetView.Provenance?.SourceTable ?? targetView.TableId;

            return new Relationship
            {
                Name = $"{targetDisplayName} ({ExtractColumnName(targetOperand)}) ↔ {sourceDisplayName} ({ExtractColumnName(sourceOperand)})",
                TargetTableId = sourceView.TableId,
                JoinExpression = $"LEFT JOIN {sourceTableSql} ON {targetTableSql}.{ExtractColumnName(targetOperand)} = {sourceTableSql}.{ExtractColumnName(sourceOperand)}",
                Confidence = original.Confidence,
                Description = original.Description,
                OverlapScore = original.OverlapScore,
                Cardinality = original.Cardinality
            };
        }

        #endregion

        // DTOs
        private class RelationshipCandidate
        {
            public SemanticViewVertex SourceView { get; set; }
            public SemanticViewVertex TargetView { get; set; }
            public ColumnVertex SourceCol { get; set; }
            public ColumnVertex TargetCol { get; set; }
            public string DiscoveryMethod { get; set; } = "unknown";
        }

        private class AiDecision
        {
            public int Index { get; set; }
            public bool IsValid { get; set; }
            public string Reasoning { get; set; }
        }

        private class AiReviewResponse
        {
            public List<AiDecision> Verdicts { get; set; } = new();
            public List<AiExtraJoin> ExtraJoins { get; set; } = new();
        }

        private class AiExtraJoin
        {
            public string SourceTable { get; set; }
            public string SourceColumn { get; set; }
            public string TargetTable { get; set; }
            public string TargetColumn { get; set; }
            public string Reasoning { get; set; }
        }
    }
}