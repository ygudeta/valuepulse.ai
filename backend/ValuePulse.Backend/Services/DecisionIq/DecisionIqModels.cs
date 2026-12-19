using System.Text.Json;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.API.Services.DecisionIq;

// ------------------------------------------------------------------ stored documents (Arango)

/// <summary>A saved DecisionIQ scenario: a template bound to entities of a product's certified ontology.</summary>
public sealed class DecisionScenarioDoc : ArangoVertex
{
    [JsonPropertyName("productId")] public string ProductId { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("template")] public string Template { get; set; } = "";
    [JsonPropertyName("bindings")] public List<DatasetBinding> Bindings { get; set; } = new();
    /// <summary>Parameter overrides only (values the user set); everything else comes from data or the template default.</summary>
    [JsonPropertyName("params")] public Dictionary<string, JsonElement> Params { get; set; } = new();
    [JsonPropertyName("options")] public SolveOptions Options { get; set; } = new();
    /// <summary>Objective configuration: {mode: weighted|single|priority, kpi, steps: [{kpi, tolerance}], targets: [{kpi, op, value}]}; null = weighted.</summary>
    [JsonPropertyName("objective")] public JsonElement? Objective { get; set; }
    [JsonPropertyName("createdBy")] public string? CreatedBy { get; set; }
    [JsonPropertyName("createdById")] public long? CreatedById { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("updatedBy")] public string? UpdatedBy { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("lastRun")] public DecisionRunSummary? LastRun { get; set; }
    /// <summary>Who besides the owner gets in: "product" = anyone with access to the data product (at <see cref="GeneralLevel"/>),
    /// "restricted" = only the people added. Missing (scenarios made before sharing) = product, run.</summary>
    [JsonPropertyName("access")] public string? Access { get; set; }
    /// <summary>view | run, for everyone with product access when <see cref="Access"/> is product</summary>
    [JsonPropertyName("generalLevel")] public string? GeneralLevel { get; set; }
    [JsonPropertyName("shares")] public List<ScenarioShare>? Shares { get; set; }
    /// <summary>The run in progress, if any (saved when it starts, cleared when it ends).</summary>
    [JsonPropertyName("running")] public RunningInfo? Running { get; set; }
    /// <summary>Scenarios proposed from a plain-words request: what was included, assumed and left out (kept with the scenario).</summary>
    [JsonPropertyName("review")] public List<ReviewItem>? Review { get; set; }
    /// <summary>The plain-words request the scenario was proposed from.</summary>
    [JsonPropertyName("request")] public string? Request { get; set; }
    /// <summary>Why the template was chosen for that request (shown with the review list).</summary>
    [JsonPropertyName("templateReason")] public string? TemplateReason { get; set; }
    /// <summary>Ontology rules switched off for this scenario only (a "Try this" copy that relaxes a conflicting rule).</summary>
    [JsonPropertyName("disabledRules")] public List<string>? DisabledRules { get; set; }
    /// <summary>The scenario this one was copied from by "Try this" or "Save as scenario" in DecisionIQ's explain tabs.</summary>
    [JsonPropertyName("copiedFrom")] public string? CopiedFrom { get; set; }
    /// <summary>Set when the copy comes from a job that stopped early: its numbers are approximate.</summary>
    [JsonPropertyName("approximate")] public bool Approximate { get; set; }
}

/// <summary>One part of a plain-words request and what became of it: included (where it landed), assumed, or not included.</summary>
public sealed class ReviewItem
{
    public const string Included = "included", Assumed = "assumed", NotIncluded = "not_included";
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    /// <summary>included | assumed | not_included</summary>
    [JsonPropertyName("group")] public string Group { get; set; } = NotIncluded;
    /// <summary>objective | rule | data | template | other</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "other";
    /// <summary>The words of the request (or the template item) this is about.</summary>
    [JsonPropertyName("part")] public string Part { get; set; } = "";
    /// <summary>Included: the editor field it landed in (Objective, Decision rules, a dataset binding).</summary>
    [JsonPropertyName("landed")] public string? Landed { get; set; }
    /// <summary>What was assumed, or why it is not included.</summary>
    [JsonPropertyName("note")] public string? Note { get; set; }
}

/// <summary>One template dataset bound to an ontology entity; fields point at physical columns of the entity's table.</summary>
public sealed class RunningInfo
{
    [JsonPropertyName("runKey")] public string RunKey { get; set; } = "";
    [JsonPropertyName("at")] public DateTime At { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    /// <summary>what it is doing now, e.g. "Reading Staffing demand", "Solving with NVIDIA cuOpt · Databricks GPU"</summary>
    [JsonPropertyName("phase")] public string Phase { get; set; } = "";
    [JsonPropertyName("solver")] public string? Solver { get; set; }
    [JsonPropertyName("step")] public int Step { get; set; }
    [JsonPropertyName("steps")] public int Steps { get; set; }
}

public sealed class ScenarioShare
{
    [JsonPropertyName("userId")] public long UserId { get; set; }
    /// <summary>view | run</summary>
    [JsonPropertyName("level")] public string Level { get; set; } = "view";
    [JsonPropertyName("addedBy")] public string? AddedBy { get; set; }
    [JsonPropertyName("addedAt")] public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("viewedAt")] public DateTime? ViewedAt { get; set; }
}

/// <summary>What a person may do with a scenario. Product permissions still apply on top (sharing never opens data).</summary>
public static class ScenarioAccess
{
    public const string View = "view", Run = "run", Owner = "owner";
    public static int Rank(string? level) => level switch { Owner => 3, Run => 2, View => 1, _ => 0 };

    /// <summary>Access of a copy (Save as scenario, Try this): never wider than the source's. Shares are not copied.</summary>
    public static (string Access, string GeneralLevel) ForCopy(DecisionScenarioDoc source) =>
        (source.Access == "restricted" ? "restricted" : "product", View);

    /// <param name="manager">a company access admin (can change role permissions): treated as an owner</param>
    public static string? LevelOf(DecisionScenarioDoc s, long userId, bool manager)
    {
        if (manager || s.CreatedById == userId) return Owner;
        var shared = s.Shares?.FirstOrDefault(x => x.UserId == userId)?.Level;
        var general = s.Access == "restricted" ? null : s.Access == null ? Run : s.GeneralLevel ?? View;
        return Rank(shared) >= Rank(general) ? shared : general;
    }
}

public sealed class ScenarioShareDto
{
    [JsonPropertyName("access")] public string Access { get; set; } = "product";
    [JsonPropertyName("generalLevel")] public string GeneralLevel { get; set; } = "view";
    [JsonPropertyName("product")] public string Product { get; set; } = "";
    [JsonPropertyName("owner")] public SharePerson? Owner { get; set; }
    [JsonPropertyName("people")] public List<SharePerson> People { get; set; } = new();
    [JsonPropertyName("canManage")] public bool CanManage { get; set; }
    [JsonPropertyName("myAccess")] public string? MyAccess { get; set; }
}

public sealed class SharePerson
{
    [JsonPropertyName("id")] public long Id { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("image")] public string? Image { get; set; }
    [JsonPropertyName("level")] public string Level { get; set; } = "view";
    [JsonPropertyName("viewedAt")] public DateTime? ViewedAt { get; set; }
}

public sealed class ScenarioShareRequest
{
    [JsonPropertyName("access")] public string? Access { get; set; }
    [JsonPropertyName("generalLevel")] public string? GeneralLevel { get; set; }
    [JsonPropertyName("people")] public List<ShareEntry> People { get; set; } = new();
    public sealed class ShareEntry
    {
        [JsonPropertyName("id")] public long Id { get; set; }
        [JsonPropertyName("level")] public string Level { get; set; } = "view";
    }
}

public sealed class DatasetBinding
{
    [JsonPropertyName("dataset")] public string Dataset { get; set; } = "";
    [JsonPropertyName("entityKey")] public string? EntityKey { get; set; }
    [JsonPropertyName("entityName")] public string? EntityName { get; set; }
    [JsonPropertyName("tableId")] public string? TableId { get; set; }
    [JsonPropertyName("table")] public string? Table { get; set; }
    /// <summary>Template field → physical column.</summary>
    [JsonPropertyName("fields")] public Dictionary<string, string> Fields { get; set; } = new();
    /// <summary>Which rows this scenario uses (one day, one carrier...). Empty = the whole table.</summary>
    [JsonPropertyName("filters")] public List<RowFilter>? Filters { get; set; }
}

public sealed class SolveOptions
{
    [JsonPropertyName("timeLimit")] public double TimeLimit { get; set; } = 30;
    [JsonPropertyName("gapRel")] public double GapRel { get; set; } = 0.01;
    [JsonPropertyName("engine")] public string Engine { get; set; } = DecisionIqCatalog.DefaultEngine;
    /// <summary>New scenarios run every available solver on the same model and keep the best plan.</summary>
    [JsonPropertyName("solver")] public string Solver { get; set; } = DecisionIqCatalog.DefaultRunSolver;
}

public sealed class DecisionRunSummary
{
    [JsonPropertyName("runKey")] public string RunKey { get; set; } = "";
    [JsonPropertyName("at")] public DateTime At { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("baseline")] public double? Baseline { get; set; }
    [JsonPropertyName("optimized")] public double? Optimized { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("label")] public string? Label { get; set; }
    [JsonPropertyName("seconds")] public double? Seconds { get; set; }
}

/// <summary>One execution of a scenario, with what was read from where and the full solver result.</summary>
public sealed class DecisionRunDoc : ArangoVertex
{
    [JsonPropertyName("productId")] public string ProductId { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("scenarioKey")] public string ScenarioKey { get; set; } = "";
    [JsonPropertyName("scenarioName")] public string ScenarioName { get; set; } = "";
    [JsonPropertyName("template")] public string Template { get; set; } = "";
    [JsonPropertyName("startedAt")] public DateTime StartedAt { get; set; }
    [JsonPropertyName("finishedAt")] public DateTime FinishedAt { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("byId")] public long? ById { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("ontology")] public RunOntology Ontology { get; set; } = new();
    [JsonPropertyName("engine")] public string Engine { get; set; } = "";
    [JsonPropertyName("solver")] public string Solver { get; set; } = "";
    [JsonPropertyName("steps")] public List<RunStep> Steps { get; set; } = new();
    [JsonPropertyName("bindings")] public List<DatasetBinding> Bindings { get; set; } = new();
    [JsonPropertyName("result")] public JsonElement? Result { get; set; }
    /// <summary>Where this run's plan was written back to the source (one entry per table and target).</summary>
    [JsonPropertyName("published")] public List<RunPublication>? Published { get; set; }
    /// <summary>while status is "running": what it is doing now</summary>
    [JsonPropertyName("phase")] public string? Phase { get; set; }
    /// <summary>Set on runs made by an explain job (what moves the result, trade-off, conflict): kept out of the scenario's own run lists.</summary>
    [JsonPropertyName("explainJob")] public string? ExplainJob { get; set; }
    /// <summary>The run the explain job started from (the page "Back to the run it explains" returns to).</summary>
    [JsonPropertyName("explainBase")] public string? ExplainBase { get; set; }
    [JsonPropertyName("explainKind")] public string? ExplainKind { get; set; }
    /// <summary>What this explain run changed compared with the scenario, in words ("Plant capacity change +10%").</summary>
    [JsonPropertyName("variant")] public string? Variant { get; set; }
}

public sealed class RunOntology
{
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("certifiedVersion")] public int? CertifiedVersion { get; set; }
    [JsonPropertyName("certifiedBy")] public string? CertifiedBy { get; set; }
    [JsonPropertyName("certifiedAt")] public DateTime? CertifiedAt { get; set; }
}

public sealed class RunStep
{
    /// <summary>check | read | solve | save</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("detail")] public string? Detail { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "ok";
    [JsonPropertyName("ms")] public double? Ms { get; set; }
    [JsonPropertyName("rows")] public long? Rows { get; set; }
    [JsonPropertyName("sql")] public string? Sql { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("connection")] public string? Connection { get; set; }
    [JsonPropertyName("table")] public string? Table { get; set; }
    [JsonPropertyName("entity")] public string? Entity { get; set; }
    [JsonPropertyName("columns")] public List<RunColumn>? Columns { get; set; }
}

public sealed class RunColumn
{
    [JsonPropertyName("field")] public string Field { get; set; } = "";
    [JsonPropertyName("column")] public string Column { get; set; } = "";
    /// <summary>The ontology property (certified attribute) this column is, or null when it is a raw column of the table.</summary>
    [JsonPropertyName("property")] public string? Property { get; set; }
}

// ------------------------------------------------------------------ template specs (from the solver service)

public sealed class TemplateSpecDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("category")] public string Category { get; set; } = "";
    [JsonPropertyName("problem")] public string Problem { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("icon")] public string? Icon { get; set; }
    [JsonPropertyName("datasets")] public List<TemplateDatasetDto> Datasets { get; set; } = new();
    [JsonPropertyName("params")] public List<JsonElement> Params { get; set; } = new();
    [JsonPropertyName("objectives")] public List<TemplateObjectiveDto> Objectives { get; set; } = new();
    /// <summary>Ontology rules the template enforces: subject dataset + rule kinds; null = the template takes no rules.</summary>
    [JsonPropertyName("rules")] public TemplateRulesDto? Rules { get; set; }
}

public sealed class TemplateObjectiveDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("sense")] public string Sense { get; set; } = "min";
    [JsonPropertyName("unit")] public string? Unit { get; set; }
}

public sealed class TemplateRulesDto
{
    /// <summary>Dataset (or list of datasets) whose bound entities the rules apply to.</summary>
    [JsonPropertyName("subject")] public JsonElement Subject { get; set; }
    [JsonPropertyName("kinds")] public List<string> Kinds { get; set; } = new();

    public List<string> Subjects => Subject.ValueKind switch
    {
        JsonValueKind.String => new List<string> { Subject.GetString()! },
        JsonValueKind.Array => Subject.EnumerateArray().Select(x => x.GetString()!).ToList(),
        _ => new List<string>(),
    };
}

public sealed class TemplateDatasetDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("required")] public bool Required { get; set; } = true;
    [JsonPropertyName("hints")] public List<string> Hints { get; set; } = new();
    [JsonPropertyName("key")] public string? Key { get; set; }
    [JsonPropertyName("fields")] public List<TemplateFieldDto> Fields { get; set; } = new();
}

public sealed class TemplateFieldDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "string";
    [JsonPropertyName("required")] public bool Required { get; set; } = true;
    [JsonPropertyName("hints")] public List<string> Hints { get; set; } = new();
    [JsonPropertyName("description")] public string? Description { get; set; }
}

// ------------------------------------------------------------------ API

public sealed class DecisionIqWorkspaceDto
{
    [JsonPropertyName("ontology")] public DecisionOntologyDto? Ontology { get; set; }
    [JsonPropertyName("templates")] public List<TemplateWithSuggestionDto> Templates { get; set; } = new();
    [JsonPropertyName("scenarios")] public List<DecisionScenarioDoc> Scenarios { get; set; } = new();
    /// <summary>Why no composable engine is offered (operational source: compute pushdown only).</summary>
    [JsonPropertyName("engineNote")] public string? EngineNote { get; set; }
    [JsonPropertyName("engines")] public List<CatalogItemDto> Engines { get; set; } = DecisionIqCatalog.Engines;
    [JsonPropertyName("solvers")] public List<CatalogItemDto> Solvers { get; set; } = DecisionIqCatalog.Solvers;
    [JsonPropertyName("service")] public string? ServiceError { get; set; }
    /// <summary>
    /// Someone else in the company can certify products. Adding bound columns to the ontology makes the caller its
    /// author, so (four-eyes) they can't certify that version themselves unless nobody else can.
    /// </summary>
    [JsonPropertyName("othersCanCertify")] public bool OthersCanCertify { get; set; }
    /// <summary>The caller may use "Describe it in words": they can create scenarios and manage the data product.</summary>
    [JsonPropertyName("canDescribe")] public bool CanDescribe { get; set; }
}

public sealed class DecisionProductDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("note")] public string? Note { get; set; }
    [JsonPropertyName("hasOntology")] public bool HasOntology { get; set; }
    [JsonPropertyName("certified")] public bool Certified { get; set; }
    [JsonPropertyName("version")] public int? Version { get; set; }
    [JsonPropertyName("entities")] public int Entities { get; set; }
    [JsonPropertyName("scenarios")] public int Scenarios { get; set; }
    [JsonPropertyName("lastRunAt")] public DateTime? LastRunAt { get; set; }
}

public sealed class DecisionOntologyDto
{
    [JsonPropertyName("version")] public int Version { get; set; }
    [JsonPropertyName("certified")] public bool Certified { get; set; }
    [JsonPropertyName("certifiedBy")] public string? CertifiedBy { get; set; }
    [JsonPropertyName("certifiedAt")] public DateTime? CertifiedAt { get; set; }
    [JsonPropertyName("certifiedVersion")] public int? CertifiedVersion { get; set; }
    [JsonPropertyName("entities")] public List<DecisionEntityDto> Entities { get; set; } = new();
}

public sealed class DecisionEntityDto
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string? Type { get; set; }
    [JsonPropertyName("color")] public string? Color { get; set; }
    [JsonPropertyName("symbol")] public string? Symbol { get; set; }
    [JsonPropertyName("tableId")] public string? TableId { get; set; }
    [JsonPropertyName("table")] public string? Table { get; set; }
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("connection")] public string? Connection { get; set; }
    [JsonPropertyName("reviewed")] public bool Reviewed { get; set; }
    [JsonPropertyName("columns")] public List<DecisionColumnDto> Columns { get; set; } = new();
}

public sealed class DecisionColumnDto
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("type")] public string? Type { get; set; }
    /// <summary>Ontology property name when this column is a (certified) attribute of the entity.</summary>
    [JsonPropertyName("property")] public string? Property { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
}

public sealed class TemplateWithSuggestionDto
{
    [JsonPropertyName("spec")] public JsonElement Spec { get; set; }
    [JsonPropertyName("suggested")] public List<DatasetBinding> Suggested { get; set; } = new();
    [JsonPropertyName("requiredDatasets")] public int RequiredDatasets { get; set; }
    [JsonPropertyName("boundRequiredDatasets")] public int BoundRequiredDatasets { get; set; }
    [JsonPropertyName("fit")] public double Fit { get; set; }
}

public sealed class CatalogItemDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonPropertyName("available")] public bool Available { get; set; }
}

public sealed class ScenarioSaveRequest
{
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("template")] public string? Template { get; set; }
    [JsonPropertyName("bindings")] public List<DatasetBinding>? Bindings { get; set; }
    [JsonPropertyName("params")] public Dictionary<string, JsonElement>? Params { get; set; }
    [JsonPropertyName("options")] public SolveOptions? Options { get; set; }
    [JsonPropertyName("objective")] public JsonElement? Objective { get; set; }
    /// <summary>Set when a scenario proposed from words is saved: the request and its review list are kept with it.</summary>
    [JsonPropertyName("review")] public List<ReviewItem>? Review { get; set; }
    [JsonPropertyName("request")] public string? Request { get; set; }
    [JsonPropertyName("templateReason")] public string? TemplateReason { get; set; }
    /// <summary>Set by the MCP create tool only: a new scenario starts visible to its creator alone.</summary>
    [JsonIgnore] public bool PrivateDraft { get; set; }
}

public sealed class ScenarioDetailDto
{
    [JsonPropertyName("scenario")] public DecisionScenarioDoc Scenario { get; set; } = new();
    [JsonPropertyName("runs")] public List<DecisionRunListItem> Runs { get; set; } = new();
    /// <summary>view | run | owner: what the caller may do (the page disables the rest)</summary>
    [JsonPropertyName("myAccess")] public string? MyAccess { get; set; }
    [JsonPropertyName("sharedCount")] public int SharedCount { get; set; }
}

public sealed class DecisionRunListItem
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("startedAt")] public DateTime StartedAt { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("baseline")] public double? Baseline { get; set; }
    [JsonPropertyName("optimized")] public double? Optimized { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
}

/// <summary>A scenario in the DecisionIQ home list: what it decides, on which product and source, and its last outcome.</summary>
public sealed class ScenarioListItemDto
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("description")] public string? Description { get; set; }
    [JsonPropertyName("productId")] public string ProductId { get; set; } = "";
    [JsonPropertyName("product")] public string Product { get; set; } = "";
    [JsonPropertyName("platform")] public string? Platform { get; set; }
    [JsonPropertyName("platformLabel")] public string? PlatformLabel { get; set; }
    [JsonPropertyName("template")] public string Template { get; set; } = "";
    [JsonPropertyName("templateName")] public string TemplateName { get; set; } = "";
    [JsonPropertyName("templateIcon")] public string? TemplateIcon { get; set; }
    [JsonPropertyName("category")] public string? Category { get; set; }
    [JsonPropertyName("problem")] public string? Problem { get; set; }
    [JsonPropertyName("engine")] public string Engine { get; set; } = "";
    [JsonPropertyName("lastRun")] public DecisionRunSummary? LastRun { get; set; }
    [JsonPropertyName("createdBy")] public string? CreatedBy { get; set; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; set; }
    [JsonPropertyName("updatedBy")] public string? UpdatedBy { get; set; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; set; }
    [JsonPropertyName("myAccess")] public string? MyAccess { get; set; }
    /// <summary>someone else's scenario shared with the caller by name</summary>
    [JsonPropertyName("sharedWithMe")] public bool SharedWithMe { get; set; }
    [JsonPropertyName("running")] public RunningInfo? Running { get; set; }
    [JsonPropertyName("sharedCount")] public int SharedCount { get; set; }
    /// <summary>the last runs, newest first (the list's "Recent runs" icons)</summary>
    [JsonPropertyName("recentRuns")] public List<RunDot> RecentRuns { get; set; } = new();
}

public sealed class RunDot
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("at")] public DateTime At { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("optimized")] public double? Optimized { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
}

/// <summary>One run in the DecisionIQ "Runs" list (all scenarios the caller can open).</summary>
public sealed class RunListRow
{
    [JsonPropertyName("key")] public string Key { get; set; } = "";
    [JsonPropertyName("scenarioKey")] public string ScenarioKey { get; set; } = "";
    [JsonPropertyName("scenario")] public string Scenario { get; set; } = "";
    [JsonPropertyName("productId")] public string ProductId { get; set; } = "";
    [JsonPropertyName("product")] public string Product { get; set; } = "";
    [JsonPropertyName("template")] public string Template { get; set; } = "";
    [JsonPropertyName("templateName")] public string TemplateName { get; set; } = "";
    [JsonPropertyName("startedAt")] public DateTime StartedAt { get; set; }
    [JsonPropertyName("finishedAt")] public DateTime? FinishedAt { get; set; }
    [JsonPropertyName("seconds")] public double? Seconds { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("byId")] public long? ById { get; set; }
    [JsonPropertyName("status")] public string Status { get; set; } = "";
    [JsonPropertyName("phase")] public string? Phase { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("engine")] public string? Engine { get; set; }
    [JsonPropertyName("solver")] public string? Solver { get; set; }
    [JsonPropertyName("solverUsed")] public string? SolverUsed { get; set; }
    [JsonPropertyName("optimized")] public double? Optimized { get; set; }
    [JsonPropertyName("baseline")] public double? Baseline { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("label")] public string? Label { get; set; }
    [JsonPropertyName("published")] public int Published { get; set; }
}

public sealed class DecisionIqException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

public static class DecisionIqCatalog
{
    public const string DefaultEngine = "source-arrow-duckdb";
    public const string DefaultSolver = "highs";
    /// <summary>What a new scenario runs with: every available solver, keeping the best plan (lowest cost, proven optimum, fastest).</summary>
    public const string DefaultRunSolver = "compare";

    /// <summary>Compute pushdown: each source runs the projection query itself (SQL Server, Oracle, MySQL, PostgreSQL, Snowflake,
    /// BigQuery, Databricks) and streams Arrow. Registered composable engines are added per company as "engine:&lt;key&gt;".</summary>
    public static CatalogItemDto Pushdown => new()
    {
        Id = DefaultEngine, Available = true, Label = "Compute pushdown (source warehouse)",
        Description = "Each source runs the query on its own compute (Snowflake, Databricks, BigQuery, SQL Server, Oracle, MySQL, PostgreSQL) and streams only the bound columns as Arrow.",
    };

    public static List<CatalogItemDto> Engines => new() { Pushdown };

    public static List<CatalogItemDto> Solvers => new()
    {
        new() { Id = DefaultSolver, Available = true, Label = "HiGHS", Description = "Open-source LP/MIP solver (MIT), modelled with PuLP." },
        new() { Id = "cpsat", Available = false, Label = "OR-Tools CP-SAT", Description = "Constraint programming for scheduling-heavy models. Not available yet." },
        new() { Id = "cuopt", Available = false, Label = "NVIDIA cuOpt (GPU)", Description = "GPU-accelerated LP/MILP for very large models. Not available yet." },
        new() { Id = "gurobi", Available = false, Label = "Gurobi (your licence)", Description = "Commercial MIP solver. Not available yet." },
    };
}
