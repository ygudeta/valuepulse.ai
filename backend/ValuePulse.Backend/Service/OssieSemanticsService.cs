using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Valuepulse.Backend.Agents.Ossie;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>An Ossie semantics request that can't be served (status code + message + optional validation issues).</summary>
    public sealed class OssieSemanticsException : Exception
    {
        public int Status { get; }
        public object? Details { get; }
        public OssieSemanticsException(int status, string message, object? details = null) : base(message)
        {
            Status = status;
            Details = details;
        }
    }

    public sealed class OssieTableRef
    {
        public string TableKey { get; set; } = "";
        public string Dataset { get; set; } = "";
        public string Source { get; set; } = "";
        public bool HasDraft { get; set; }
    }

    public sealed class OssieDraftInfo
    {
        public string Scope { get; set; } = "";
        public long? UpdatedBy { get; set; }
        public string? UpdatedByName { get; set; }
        public DateTime UpdatedAt { get; set; }
        /// <summary>The live semantics changed after this draft was saved (a rebuild or another certify).</summary>
        public bool LiveChangedSinceDraft { get; set; }
    }

    public sealed class OssieSemanticsResponse
    {
        public string Yaml { get; set; } = "";
        /// <summary>"live" (what the AI uses now) or "draft" (pending edits over live).</summary>
        public string Version { get; set; } = "live";
        public string SpecVersion { get; set; } = OssieSpec.Version;
        public bool HasDraft { get; set; }
        /// <summary>One entry per table that has a pending draft.</summary>
        public List<OssieDraftInfo> Drafts { get; set; } = new();
        public DateTime? CertifiedAt { get; set; }
        public string? CertifiedBy { get; set; }
        public List<OssieTableRef> Tables { get; set; } = new();
        /// <summary>Tables of the product that have no semantics yet (not in the document).</summary>
        public List<string> TablesWithoutSemantics { get; set; } = new();
        public List<OssieIssue> Issues { get; set; } = new();
    }

    public sealed class OssieAssistResponse
    {
        /// <summary>The full revised document (not saved).</summary>
        public string Yaml { get; set; } = "";
        public string Summary { get; set; } = "";
        public bool Valid { get; set; }
        public int Errors { get; set; }
        public int Warnings { get; set; }
        public List<OssieIssue> Issues { get; set; } = new();
    }

    public sealed class OssieValidateResponse
    {
        public bool Valid { get; set; }
        public int Errors { get; set; }
        public int Warnings { get; set; }
        public List<OssieIssue> Issues { get; set; } = new();
    }

    /// <summary>
    /// Product / table semantics as Apache Ossie YAML: export (live or draft), validate, save as a draft and certify.
    /// A draft never touches the live semantics; certify copies it onto the live view (what the AI and the semantics
    /// tab read) and clears it.
    /// </summary>
    public class OssieSemanticsService
    {
        private readonly ISemanticViewRepository _views;
        private readonly ArangoGraphService _arango;
        private readonly AppDbContext _db;
        private readonly ICurrentUserContext _current;
        private readonly TenantScope _tenant;
        private readonly OpenAIService _ai;

        public OssieSemanticsService(ISemanticViewRepository views, ArangoGraphService arango, AppDbContext db, ICurrentUserContext current, TenantScope tenant, OpenAIService ai)
        {
            _views = views;
            _arango = arango;
            _db = db;
            _current = current;
            _tenant = tenant;
            _ai = ai;
        }

        private sealed record TableCtx(string Key, SemanticViewVertex View, string Source, string? Name, string? Engine, List<ColumnVertex> Columns);

        private sealed record Scope(string Kind, string Name, string? Description, long? ProductId, string? Kit, List<TableCtx> Tables, List<string> Missing)
        {
            public string DraftScope => ProductId != null ? $"product:{ProductId}" : "table";
        }

        // ------------------------------------------------------------------ public API

        public async Task<OssieSemanticsResponse> ExportProductAsync(long productId, bool draft, CancellationToken ct) =>
            Export(await LoadProductAsync(productId, ct), draft);

        public async Task<OssieSemanticsResponse> ExportTableAsync(string tableKey, bool draft, CancellationToken ct) =>
            Export(await LoadTableScopeAsync(tableKey, ct), draft);

        public async Task<OssieValidateResponse> ValidateProductAsync(long productId, string yaml, CancellationToken ct) =>
            Summarize(Validate(await LoadProductAsync(productId, ct), yaml).Issues);

        public async Task<OssieValidateResponse> ValidateTableAsync(string tableKey, string yaml, CancellationToken ct) =>
            Summarize(Validate(await LoadTableScopeAsync(tableKey, ct), yaml).Issues);

        /// <summary>Validation without any table context (schema + reference rules only).</summary>
        public static OssieValidateResponse ValidateStandalone(string yaml) => Summarize(OssieValidator.Validate(yaml).Issues);

        public async Task<OssieSemanticsResponse> SaveProductDraftAsync(long productId, string yaml, CancellationToken ct) =>
            await SaveDraftAsync(await LoadProductAsync(productId, ct), yaml, ct);

        public async Task<OssieSemanticsResponse> SaveTableDraftAsync(string tableKey, string yaml, CancellationToken ct) =>
            await SaveDraftAsync(await LoadTableScopeAsync(tableKey, ct), yaml, ct);

        public async Task<OssieSemanticsResponse> DiscardProductDraftAsync(long productId, CancellationToken ct) =>
            await DiscardAsync(await LoadProductAsync(productId, ct), ct);

        public async Task<OssieSemanticsResponse> DiscardTableDraftAsync(string tableKey, CancellationToken ct) =>
            await DiscardAsync(await LoadTableScopeAsync(tableKey, ct), ct);

        public async Task<OssieSemanticsResponse> CertifyProductAsync(long productId, bool force, CancellationToken ct) =>
            await CertifyAsync(await LoadProductAsync(productId, ct), force, ct);

        public async Task<OssieSemanticsResponse> CertifyTableAsync(string tableKey, bool force, CancellationToken ct) =>
            await CertifyAsync(await LoadTableScopeAsync(tableKey, ct), force, ct);

        /// <summary>PulseIQ revises the product's YAML as asked (validated, repaired once); nothing is saved.</summary>
        public async Task<OssieAssistResponse> AssistProductAsync(long productId, string yaml, string prompt, string? selection, CancellationToken ct) =>
            await AssistAsync(await LoadProductAsync(productId, ct), yaml, prompt, selection, ct);

        public async Task<OssieAssistResponse> AssistTableAsync(string tableKey, string yaml, string prompt, string? selection, CancellationToken ct) =>
            await AssistAsync(await LoadTableScopeAsync(tableKey, ct), yaml, prompt, selection, ct);

        // ------------------------------------------------------------------ loading

        private async Task<Scope> LoadProductAsync(long productId, CancellationToken ct)
        {
            var companyId = _current.CompanyId;
            var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == productId && p.CompanyId == companyId, ct)
                ?? throw new OssieSemanticsException(404, $"Product {productId} not found.");
            var keys = new List<string>();
            if (product.Kit == "asset")
            {
                if (!string.IsNullOrWhiteSpace(product.RepositoryId)) keys.Add(product.RepositoryId);
            }
            else if (product.Assets?.Count > 0)
            {
                var assets = await _db.Products.AsNoTracking()
                    .Where(p => product.Assets.Contains(p.Id) && p.CompanyId == companyId)
                    .Select(p => new { p.Id, p.RepositoryId }).ToListAsync(ct);
                // keep the product's asset order
                foreach (var id in product.Assets)
                {
                    var key = assets.FirstOrDefault(a => a.Id == id)?.RepositoryId;
                    if (!string.IsNullOrWhiteSpace(key) && !keys.Contains(key, StringComparer.OrdinalIgnoreCase)) keys.Add(key);
                }
            }
            if (keys.Count == 0) throw new OssieSemanticsException(404, $"Product {productId} has no tables.");

            var tables = new List<TableCtx>();
            var missing = new List<string>();
            foreach (var key in keys)
            {
                var t = await LoadTableAsync(key, ct);
                if (t == null) missing.Add(NormalizeKey(key));
                else tables.Add(t);
            }
            if (tables.Count == 0) throw new OssieSemanticsException(404, $"No semantics found for product {productId}. Generate them first.");
            return new Scope("product", product.Name ?? $"product_{productId}", null, productId, product.Kit, tables, missing);
        }

        private async Task<Scope> LoadTableScopeAsync(string tableKey, CancellationToken ct)
        {
            var t = await LoadTableAsync(tableKey, ct) ?? throw new OssieSemanticsException(404, $"No semantics found for table {tableKey}.");
            return new Scope("table", t.Name ?? t.Source, null, null, "table", new List<TableCtx> { t }, new List<string>());
        }

        private async Task<TableCtx?> LoadTableAsync(string rawKey, CancellationToken ct)
        {
            var key = NormalizeKey(rawKey);
            if (string.IsNullOrEmpty(key) || !await _tenant.CatalogBelongsAsync(_current.CompanyId, key, ct)) return null;
            var view = await _views.GetLatestViewForTableAsync($"Table/{key}");
            if (view == null) return null;

            TableWithColumnsDto? table = null;
            try { table = await _arango.GetTableWithColumnsByIdAsync($"Table/{key}"); } catch { /* columns are optional */ }
            var engine = view.Provenance?.SourceSystem;
            if ((string.IsNullOrWhiteSpace(engine) || engine == "Unknown") && table?.Table?.Id != null)
            {
                try { engine = (await _arango.GetTableHierarchyByIdAsync(table.Table.Id))?.Database?.Type ?? engine; } catch { /* keep what the view says */ }
            }
            var source = table?.Table?.FullName ?? view.Provenance?.SourceTable ?? table?.Table?.Name ?? key;
            var columns = table?.Columns?.Count > 0 ? table.Columns : view.Columns ?? new List<ColumnVertex>();
            return new TableCtx(key, view, source, table?.Table?.Name, engine, columns);
        }

        // ------------------------------------------------------------------ export

        private OssieSemanticsResponse Export(Scope scope, bool draft, List<OssieIssue>? issues = null)
        {
            var response = new OssieSemanticsResponse
            {
                Version = draft ? "draft" : "live",
                TablesWithoutSemantics = scope.Missing,
                Issues = issues ?? new List<OssieIssue>(),
            };
            var doc = OssieMapper.ToOssie(ModelInput(scope, draft));
            for (var i = 0; i < scope.Tables.Count; i++)
            {
                var t = scope.Tables[i];
                response.Tables.Add(new OssieTableRef { TableKey = t.Key, Dataset = doc.Datasets[i].Name, Source = t.Source, HasDraft = t.View.Draft != null });
                if (t.View.Draft != null)
                    response.Drafts.Add(new OssieDraftInfo
                    {
                        Scope = t.View.Draft.Scope,
                        UpdatedBy = t.View.Draft.UpdatedBy,
                        UpdatedByName = t.View.Draft.UpdatedByName,
                        UpdatedAt = t.View.Draft.UpdatedAt,
                        LiveChangedSinceDraft = t.View.Draft.BaseHash != null && t.View.Draft.BaseHash != LiveHash(t.View),
                    });
            }
            response.HasDraft = response.Drafts.Count > 0;
            var certified = scope.Tables.Select(t => t.View).Where(v => v.CertifiedAt != null).OrderByDescending(v => v.CertifiedAt).FirstOrDefault();
            response.CertifiedAt = certified?.CertifiedAt;
            response.CertifiedBy = certified?.CertifiedByName;

            // the draft exactly as the person typed it (comments, order) when every table's draft came from that one save
            var drafts = scope.Tables.Select(t => t.View.Draft).ToList();
            if (draft && drafts.All(d => d != null && d.Scope == scope.DraftScope && d.SourceYaml != null)
                && drafts.Select(d => d!.SourceYaml).Distinct().Count() == 1)
                response.Yaml = drafts[0]!.SourceYaml!;
            else
                response.Yaml = OssieYaml.ToYaml(doc);
            return response;
        }

        private static OssieModelInput ModelInput(Scope scope, bool draft) => new()
        {
            Name = scope.Name,
            Description = scope.Description,
            ProductId = scope.ProductId,
            Kit = scope.Kit,
            Tables = scope.Tables.Select(t => new OssieTableInput
            {
                View = draft && t.View.Draft != null ? WithDraft(t.View, t.View.Draft) : t.View,
                TableKey = t.Key,
                Source = t.Source,
                TableName = t.Name,
                Engine = t.Engine,
                Columns = t.Columns,
            }).ToList(),
        };

        /// <summary>A copy of the live view with the draft's semantics in place of the live ones.</summary>
        private static SemanticViewVertex WithDraft(SemanticViewVertex live, SemanticViewDraft d) => new()
        {
            Key = live.Key,
            Id = live.Id,
            TableId = live.TableId,
            Version = live.Version,
            Status = live.Status,
            Method = live.Method,
            Label = live.Label,
            Health = live.Health,
            Provenance = live.Provenance,
            Table = live.Table,
            Columns = live.Columns,
            TableColumns = live.TableColumns,
            CertifiedAt = live.CertifiedAt,
            CertifiedBy = live.CertifiedBy,
            CertifiedByName = live.CertifiedByName,
            Draft = d,
            Description = d.Description ?? live.Description,
            RowGranularity = d.RowGranularity ?? live.RowGranularity,
            UniqueKey = d.UniqueKey ?? new List<string>(),
            Measures = d.Measures ?? new List<Measure>(),
            Dimensions = d.Dimensions ?? new List<Dimension>(),
            Relationships = d.Relationships ?? new List<Relationship>(),
            Kpis = d.Kpis ?? live.Kpis,
            SampleQueries = d.SampleQueries ?? live.SampleQueries,
            Ossie = d.Ossie,
        };

        // ------------------------------------------------------------------ validate / import

        private sealed record Checked(List<OssieIssue> Issues, OssieImportResult? Import);

        private static Checked Validate(Scope scope, string yaml)
        {
            if (string.IsNullOrWhiteSpace(yaml))
                return new Checked(new List<OssieIssue> { new("$", "The document is empty.", OssieIssue.Error) }, null);
            var ctx = new OssieValidationContext { KnownSources = new HashSet<string>(scope.Tables.Select(t => t.Source), StringComparer.OrdinalIgnoreCase) };
            foreach (var t in scope.Tables)
                if (t.Columns.Count > 0)
                    ctx.ColumnsBySource[t.Source] = new HashSet<string>(t.Columns.Select(c => c.Name).Where(n => !string.IsNullOrEmpty(n)), StringComparer.OrdinalIgnoreCase);

            var result = OssieValidator.Validate(yaml, ctx);
            var issues = result.Issues;
            if (result.Document == null || !result.IsValid) return new Checked(issues, null);

            var import = OssieMapper.FromOssie(result.Document, new OssieImportOptions
            {
                ResolveTableKey = (vpTableId, source) => Resolve(scope, vpTableId, source),
                EngineForTableKey = key => scope.Tables.FirstOrDefault(t => t.Key == key)?.Engine,
            });
            issues.AddRange(import.Issues);

            foreach (var dup in import.Datasets.Where(d => d.TableKey != null).GroupBy(d => d.TableKey!).Where(g => g.Count() > 1))
                issues.Add(new OssieIssue("datasets", $"Datasets {string.Join(", ", dup.Select(d => $"'{d.DatasetName}'"))} all describe the same table; keep one.", OssieIssue.Error));
            var covered = new HashSet<string>(import.Datasets.Where(d => d.TableKey != null).Select(d => d.TableKey!));
            foreach (var t in scope.Tables.Where(t => !covered.Contains(t.Key)))
                issues.Add(new OssieIssue("datasets", $"Table {t.Source} isn't in the document; its semantics stay as they are.", OssieIssue.Warning));
            return new Checked(issues, import);
        }

        /// <summary>A dataset is a table of this scope by its ValuePulse table id, else by its source name.</summary>
        private static string? Resolve(Scope scope, string? vpTableId, string source)
        {
            if (vpTableId != null)
            {
                var byId = scope.Tables.FirstOrDefault(t => string.Equals(t.Key, NormalizeKey(vpTableId), StringComparison.OrdinalIgnoreCase));
                if (byId != null) return byId.Key;
            }
            if (string.IsNullOrWhiteSpace(source)) return null;
            var s = Unquote(source);
            var exact = scope.Tables.FirstOrDefault(t => string.Equals(Unquote(t.Source), s, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact.Key;
            // "flights" or "ops.flights" for "airline.ops.flights" when that is unambiguous
            var suffix = scope.Tables.Where(t => Unquote(t.Source).EndsWith("." + s, StringComparison.OrdinalIgnoreCase) || string.Equals(t.Name, s, StringComparison.OrdinalIgnoreCase)).ToList();
            return suffix.Count == 1 ? suffix[0].Key : null;
        }

        private static OssieValidateResponse Summarize(List<OssieIssue> issues) => new()
        {
            Issues = issues,
            Errors = issues.Count(i => i.Severity == OssieIssue.Error),
            Warnings = issues.Count(i => i.Severity == OssieIssue.Warning),
            Valid = issues.All(i => i.Severity != OssieIssue.Error),
        };

        // ------------------------------------------------------------------ AI co-author

        private async Task<OssieAssistResponse> AssistAsync(Scope scope, string yaml, string prompt, string? selection, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(prompt)) throw new OssieSemanticsException(400, "Say what PulseIQ should change.");
            // an empty editor starts from the current draft (or live) document
            if (string.IsNullOrWhiteSpace(yaml)) yaml = Export(scope, draft: true).Yaml;

            var request = new OssieAssistRequest
            {
                Yaml = yaml,
                Prompt = prompt,
                Selection = string.IsNullOrWhiteSpace(selection) ? null : selection,
                Tables = scope.Tables.Select(t => new OssieAssistTable(t.Source, t.Engine, t.Columns)).ToList(),
            };
            var context = new AiModelRequestContext
            {
                CompanyId = _current.CompanyId > 0 ? _current.CompanyId : null,
                UserId = _current.UserId > 0 ? _current.UserId : null,
                ComponentId = "semantic-model-coauthor",
                ComponentName = "Semantic Model Co-author",
                TierKey = "tier1",
                MaxTokens = 32000,
            };
            OssieAssistResult result;
            try
            {
                result = await OssieAssistant.RunAsync(request, (p, c) => _ai.GetChatCompletionAsync(p, context, c), text => Validate(scope, text).Issues, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OssieSemanticsException)
            {
                throw new OssieSemanticsException(502, "PulseIQ couldn't revise the semantic model: " + ex.Message);
            }
            var summary = Summarize(result.Issues);
            return new OssieAssistResponse
            {
                Yaml = result.Yaml, Summary = result.Summary, Issues = summary.Issues,
                Valid = summary.Valid, Errors = summary.Errors, Warnings = summary.Warnings,
            };
        }

        // ------------------------------------------------------------------ draft / certify

        private async Task<OssieSemanticsResponse> SaveDraftAsync(Scope scope, string yaml, CancellationToken ct)
        {
            var check = Validate(scope, yaml);
            if (check.Import == null || check.Issues.Any(i => i.Severity == OssieIssue.Error))
                throw new OssieSemanticsException(422, "The document has errors; nothing was saved.", Summarize(check.Issues));

            var userName = await UserNameAsync(ct);
            var now = DateTime.UtcNow;
            foreach (var imported in check.Import.Datasets.Where(d => d.TableKey != null))
            {
                var t = scope.Tables.First(x => x.Key == imported.TableKey);
                var v = imported.View;
                var draft = new SemanticViewDraft
                {
                    Description = v.Description,
                    RowGranularity = v.RowGranularity,
                    UniqueKey = v.UniqueKey ?? new List<string>(),
                    Measures = v.Measures ?? new List<Measure>(),
                    Dimensions = v.Dimensions ?? new List<Dimension>(),
                    Relationships = v.Relationships ?? new List<Relationship>(),
                    Kpis = v.Kpis?.Count > 0 ? v.Kpis : null,
                    SampleQueries = v.SampleQueries?.Count > 0 ? v.SampleQueries : null,
                    Ossie = v.Ossie,
                    SourceYaml = yaml,
                    Scope = scope.DraftScope,
                    UpdatedBy = _current.UserId,
                    UpdatedByName = userName,
                    UpdatedAt = now,
                    BaseHash = LiveHash(t.View),
                };
                await _views.SaveDraftAsync(t.View.Key ?? t.Key, draft);
                t.View.Draft = draft;
            }
            return Export(scope, draft: true, check.Issues);
        }

        private async Task<OssieSemanticsResponse> DiscardAsync(Scope scope, CancellationToken ct)
        {
            var withDraft = scope.Tables.Where(t => t.View.Draft != null).ToList();
            if (withDraft.Count == 0) throw new OssieSemanticsException(404, "There is no draft to discard.");
            foreach (var t in withDraft)
            {
                await _views.DiscardDraftAsync(t.View.Key ?? t.Key);
                t.View.Draft = null;
            }
            return Export(scope, draft: false);
        }

        private async Task<OssieSemanticsResponse> CertifyAsync(Scope scope, bool force, CancellationToken ct)
        {
            var withDraft = scope.Tables.Where(t => t.View.Draft != null).ToList();
            if (withDraft.Count == 0) throw new OssieSemanticsException(409, "There is no draft to certify. Save the Ossie YAML as a draft first.");

            // four-eyes: whoever wrote the draft doesn't certify it, unless nobody else in the company can
            if (await AuthorMustAskAnotherAsync(_db, _current.CompanyId, _current.UserId,
                    withDraft.Any(t => t.View.Draft!.UpdatedBy == _current.UserId), ct))
                throw new OssieSemanticsException(403,
                    "You saved this draft, so someone else must certify it (four-eyes review). Ask another person who can certify products.");

            var stale = withDraft.Where(t => t.View.Draft!.BaseHash != null && t.View.Draft.BaseHash != LiveHash(t.View)).Select(t => t.Source).ToList();
            if (stale.Count > 0 && !force)
                throw new OssieSemanticsException(409,
                    $"The live semantics of {string.Join(", ", stale)} changed after the draft was saved. Review the draft and certify again with force=true to replace them.",
                    new { tables = stale });

            // what is certified must be a valid document as a whole
            var composed = OssieMapper.ToYaml(ModelInput(scope, draft: true));
            var errors = OssieValidator.Validate(composed).Issues.Where(i => i.Severity == OssieIssue.Error).ToList();
            if (errors.Count > 0)
                throw new OssieSemanticsException(422, "The draft isn't a valid Ossie model; fix it before certifying.", Summarize(errors));

            var userName = await UserNameAsync(ct);
            var now = DateTime.UtcNow;
            for (var i = 0; i < scope.Tables.Count; i++)
            {
                var t = scope.Tables[i];
                if (t.View.Draft == null) continue;
                var saved = await _views.ApplyDraftAsync(t.View.Key ?? t.Key, t.View.Draft, _current.UserId, userName, now);
                if (saved != null) scope.Tables[i] = t with { View = saved };
            }
            return Export(scope, draft: false);
        }

        /// <summary>
        /// The four-eyes rule for semantics and glossary certification: the author of the version being certified must
        /// leave it to someone else, unless they are the only active person who may certify products.
        /// </summary>
        public static async Task<bool> AuthorMustAskAnotherAsync(AppDbContext db, long companyId, long certifierId, bool certifierIsAuthor, CancellationToken ct) =>
            certifierIsAuthor && await AnotherCertifierExistsAsync(db, companyId, certifierId, ct);

        /// <summary>
        /// Is there another active person (not a service or support account) whose role may certify products?
        /// When there isn't (a lone admin), the author may certify their own work.
        /// </summary>
        public static async Task<bool> AnotherCertifierExistsAsync(AppDbContext db, long companyId, long userId, CancellationToken ct)
        {
            var roles = await db.Roles.AsNoTracking().Where(r => r.CompanyId == companyId).Select(r => new { r.Id, r.Scopes }).ToListAsync(ct);
            var certifierRoles = roles
                .Where(r => r.Scopes != null && r.Scopes.TryGetValue("products", out var keys) && keys != null && keys.Contains("productCertify"))
                .Select(r => r.Id).ToList();
            if (certifierRoles.Count == 0) return false;
            return await db.Users.AsNoTracking().AnyAsync(u => u.CompanyId == companyId && u.Id != userId && u.Status == "active"
                                                              && u.Kind != "service" && u.Kind != "support" && certifierRoles.Contains(u.RoleId), ct);
        }

        private async Task<string?> UserNameAsync(CancellationToken ct)
        {
            try
            {
                var id = _current.UserId;
                return await _db.Users.AsNoTracking().Where(u => u.Id == id).Select(u => u.Name).FirstOrDefaultAsync(ct);
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Fingerprint of the live semantics a draft replaces (to notice a rebuild/certify in between).</summary>
        internal static string LiveHash(SemanticViewVertex v)
        {
            var json = JsonSerializer.Serialize(new
            {
                v.Description,
                v.RowGranularity,
                v.UniqueKey,
                Measures = v.Measures?.Select(m => new { m.Name, m.Expression, m.Label, m.Description, m.DataType, m.Synonyms }),
                Dimensions = v.Dimensions?.Select(d => new { d.Name, d.Expression, d.Label, d.Description, d.DataType, d.IsTimeHierarchy, d.Synonyms }),
                Relationships = v.Relationships?.Select(r => new { r.Name, r.TargetTableId, r.JoinExpression, r.Cardinality }),
            });
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..16].ToLowerInvariant();
        }

        private static string NormalizeKey(string? key)
        {
            key = (key ?? "").Trim();
            return key.StartsWith("Table/", StringComparison.OrdinalIgnoreCase) ? key[6..] : key;
        }

        private static string Unquote(string s) => s.Replace("\"", "").Replace("`", "").Replace("[", "").Replace("]", "").Trim();
    }
}
