using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ValuePulse.Backend.Models.Graph.Base;

namespace ValuePulse.Backend.API.Services.DecisionIq;

// ------------------------------------------------------------------ stored explain jobs (Arango, no migration)

/// <summary>
/// One "explain the plan" job on a finished (or infeasible) run: what moves the result, the trade-off curve, or why no
/// plan exists. Every number comes from an individual run of the existing solver, stored like any run and tagged with
/// the job, so a bar or a point opens the run behind it. A job is capped by runs and seconds; one that stops early
/// (cap, time or cancel) is approximate everywhere it is shown.
/// </summary>
public sealed class DecisionExplainJob : ArangoVertex
{
    public const string Sensitivity = "sensitivity", TradeOff = "tradeoff", Conflict = "conflict";
    public const string Running = "running", Done = "done", Cancelled = "cancelled", Stopped = "stopped", Failed = "failed";

    [JsonPropertyName("productId")] public string ProductId { get; set; } = "";
    [JsonPropertyName("companyId")] public long CompanyId { get; set; }
    [JsonPropertyName("kind")] public string Kind { get; set; } = Sensitivity;
    [JsonPropertyName("scenarioKey")] public string ScenarioKey { get; set; } = "";
    [JsonPropertyName("scenarioName")] public string ScenarioName { get; set; } = "";
    /// <summary>The run the job explains (the page it was started from).</summary>
    [JsonPropertyName("baseRunKey")] public string BaseRunKey { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = Running;
    /// <summary>cap | time | cancelled | null (finished everything it planned)</summary>
    [JsonPropertyName("stopReason")] public string? StopReason { get; set; }
    /// <summary>The job stopped before it finished its plan, or a solve inside it stopped at its own limit.</summary>
    [JsonPropertyName("approximate")] public bool Approximate { get; set; }
    [JsonPropertyName("startedAt")] public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    [JsonPropertyName("finishedAt")] public DateTime? FinishedAt { get; set; }
    [JsonPropertyName("by")] public string? By { get; set; }
    [JsonPropertyName("byId")] public long? ById { get; set; }
    [JsonPropertyName("settings")] public ExplainSettings Settings { get; set; } = new();
    [JsonPropertyName("planned")] public int Planned { get; set; }
    [JsonPropertyName("runsDone")] public int RunsDone { get; set; }
    [JsonPropertyName("secondsUsed")] public double SecondsUsed { get; set; }
    [JsonPropertyName("solver")] public string? Solver { get; set; }
    [JsonPropertyName("objectiveLabel")] public string? ObjectiveLabel { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("sense")] public string? Sense { get; set; }
    [JsonPropertyName("phase")] public string? Phase { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    /// <summary>The run every effect is measured against (sensitivity): solved again inside the job on today's data.</summary>
    [JsonPropertyName("reference")] public ExplainReference? Reference { get; set; }
    [JsonPropertyName("items")] public List<ExplainItem> Items { get; set; } = new();
    [JsonPropertyName("points")] public List<TradePoint> Points { get; set; } = new();
    [JsonPropertyName("conflict")] public ConflictResult? ConflictResult { get; set; }
}

public sealed class ExplainSettings
{
    [JsonPropertyName("stepPct")] public double StepPct { get; set; } = 10;
    [JsonPropertyName("maxRuns")] public int MaxRuns { get; set; } = 24;
    [JsonPropertyName("maxSeconds")] public int MaxSeconds { get; set; } = 180;
    [JsonPropertyName("limits")] public List<string> Limits { get; set; } = new();
    [JsonPropertyName("goalA")] public string? GoalA { get; set; }
    [JsonPropertyName("goalB")] public string? GoalB { get; set; }
    [JsonPropertyName("plans")] public int Plans { get; set; } = 5;
}

public sealed class ExplainReference
{
    [JsonPropertyName("runKey")] public string RunKey { get; set; } = "";
    [JsonPropertyName("objective")] public double? Objective { get; set; }
    /// <summary>The objective of the run the page showed; differs when the data or the rules changed since.</summary>
    [JsonPropertyName("shownObjective")] public double? ShownObjective { get; set; }
}

/// <summary>One bar of "What moves the result": a limit moved up or down by the step, and the run that did it.</summary>
public sealed class ExplainItem
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("limitId")] public string LimitId { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    /// <summary>param | target | rule</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "param";
    /// <summary>up | down</summary>
    [JsonPropertyName("direction")] public string Direction { get; set; } = "up";
    [JsonPropertyName("baseValue")] public double BaseValue { get; set; }
    [JsonPropertyName("newValue")] public double? NewValue { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("runKey")] public string? RunKey { get; set; }
    [JsonPropertyName("objective")] public double? Objective { get; set; }
    /// <summary>objective of this run minus the reference run's objective</summary>
    [JsonPropertyName("effect")] public double? Effect { get; set; }
    /// <summary>done | infeasible | failed | skipped | pending</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "pending";
    [JsonPropertyName("note")] public string? Note { get; set; }
    [JsonPropertyName("solverUsed")] public string? SolverUsed { get; set; }
    [JsonPropertyName("approximate")] public bool Approximate { get; set; }
}

/// <summary>One plan on the trade-off curve: the best plan for goal A that still reaches a bound on goal B.</summary>
public sealed class TradePoint
{
    [JsonPropertyName("index")] public int Index { get; set; }
    /// <summary>0 = the best plan for goal A, 1 = the best plan for goal B; in between, how far toward B</summary>
    [JsonPropertyName("weightB")] public double WeightB { get; set; }
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("runKey")] public string? RunKey { get; set; }
    [JsonPropertyName("goalA")] public double? GoalA { get; set; }
    [JsonPropertyName("goalB")] public double? GoalB { get; set; }
    [JsonPropertyName("objective")] public double? Objective { get; set; }
    [JsonPropertyName("bound")] public double? Bound { get; set; }
    /// <summary>done | infeasible | failed | pending</summary>
    [JsonPropertyName("status")] public string Status { get; set; } = "pending";
    /// <summary>Same plan as an earlier point: not drawn again.</summary>
    [JsonPropertyName("duplicate")] public bool Duplicate { get; set; }
    [JsonPropertyName("approximate")] public bool Approximate { get; set; }
    [JsonPropertyName("objectiveConfig")] public JsonElement? ObjectiveConfig { get; set; }
    [JsonPropertyName("savedScenarioKey")] public string? SavedScenarioKey { get; set; }
    [JsonPropertyName("savedRunKey")] public string? SavedRunKey { get; set; }
}

/// <summary>The smallest set of rules and targets that cannot hold together, and what relaxing each would cost.</summary>
public sealed class ConflictResult
{
    /// <summary>Taking away any one member makes the model solvable (proved by the runs of this job).</summary>
    [JsonPropertyName("minimal")] public bool Minimal { get; set; }
    [JsonPropertyName("members")] public List<ConflictMember> Members { get; set; } = new();
    [JsonPropertyName("relaxations")] public List<Relaxation> Relaxations { get; set; } = new();
    [JsonPropertyName("note")] public string? Note { get; set; }
}

public sealed class ConflictMember
{
    /// <summary>target | rule</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "target";
    [JsonPropertyName("targetIndex")] public int? TargetIndex { get; set; }
    [JsonPropertyName("ruleId")] public string? RuleId { get; set; }
    [JsonPropertyName("text")] public string Text { get; set; } = "";
}

public sealed class Relaxation
{
    [JsonPropertyName("index")] public int Index { get; set; }
    /// <summary>relax_target | disable_rule</summary>
    [JsonPropertyName("type")] public string Type { get; set; } = "relax_target";
    [JsonPropertyName("text")] public string Text { get; set; } = "";
    [JsonPropertyName("targetIndex")] public int? TargetIndex { get; set; }
    [JsonPropertyName("from")] public double? From { get; set; }
    [JsonPropertyName("to")] public double? To { get; set; }
    [JsonPropertyName("ruleId")] public string? RuleId { get; set; }
    /// <summary>The plan's objective once this relaxation is applied, in the scenario's own unit.</summary>
    [JsonPropertyName("cost")] public double? Cost { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("runKey")] public string? RunKey { get; set; }
    [JsonPropertyName("triedScenarioKey")] public string? TriedScenarioKey { get; set; }
    [JsonPropertyName("triedRunKey")] public string? TriedRunKey { get; set; }
}

// ------------------------------------------------------------------ requests and the limits a run exposes

public sealed class ExplainStartRequest
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = DecisionExplainJob.Sensitivity;
    [JsonPropertyName("stepPct")] public double? StepPct { get; set; }
    [JsonPropertyName("limits")] public List<string>? Limits { get; set; }
    [JsonPropertyName("goalA")] public string? GoalA { get; set; }
    [JsonPropertyName("goalB")] public string? GoalB { get; set; }
    [JsonPropertyName("plans")] public int? Plans { get; set; }
    [JsonPropertyName("maxRuns")] public int? MaxRuns { get; set; }
    [JsonPropertyName("maxSeconds")] public int? MaxSeconds { get; set; }
}

/// <summary>A numeric limit of the scenario that a sensitivity job can move: a parameter, a target or a rule's limit.</summary>
public sealed class ExplainLimit
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    /// <summary>param | target | rule</summary>
    [JsonPropertyName("kind")] public string Kind { get; set; } = "param";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("value")] public double Value { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
    [JsonPropertyName("min")] public double? Min { get; set; }
    [JsonPropertyName("max")] public double? Max { get; set; }
    [JsonPropertyName("integer")] public bool Integer { get; set; }
}

public sealed class ExplainLimits
{
    [JsonPropertyName("limits")] public List<ExplainLimit> Limits { get; set; } = new();
    [JsonPropertyName("goals")] public List<ExplainGoal> Goals { get; set; } = new();
    [JsonPropertyName("targets")] public int Targets { get; set; }
    [JsonPropertyName("hardRules")] public int HardRules { get; set; }
    [JsonPropertyName("unit")] public string? Unit { get; set; }
}

public sealed class ExplainGoal
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("label")] public string Label { get; set; } = "";
    [JsonPropertyName("sense")] public string Sense { get; set; } = "min";
    [JsonPropertyName("unit")] public string? Unit { get; set; }
}

/// <summary>What one variant run changes compared with the scenario as saved. Nothing here is ever written to the scenario.</summary>
public sealed class RunOverrides
{
    public Dictionary<string, double> Params { get; } = new();
    public Dictionary<string, double> RuleLimits { get; } = new();
    public HashSet<string> DisabledRules { get; } = new();
    /// <summary>Replaces the scenario's objective configuration (targets included) for this run.</summary>
    public JsonObject? Objective { get; set; }
    public string? JobKey { get; set; }
    public string? BaseRunKey { get; set; }
    public string? Kind { get; set; }
    public string? Label { get; set; }
}

// ------------------------------------------------------------------ pure planning (no solver, no storage)

public static class ExplainPlanner
{
    public const int MaxRunsCap = 60, MaxSecondsCap = 900;

    /// <summary>The limit moved one step up or down. Null value = not moved, with the reason.</summary>
    public static (double? Value, string? Skip) Step(ExplainLimit l, string direction, double stepPct)
    {
        var sign = direction == "up" ? 1.0 : -1.0;
        double v;
        if (l.Value != 0) v = l.Value * (1 + sign * stepPct / 100);
        else if (l.Unit is "%" or "pts") v = sign * stepPct; // a limit at 0 moves by the step itself, in its own points
        else return (null, "Its value is 0, so a percentage step does not move it.");
        if (l.Integer) v = Math.Round(v);
        if (l.Min is { } mn && v < mn) v = mn;
        if (l.Max is { } mx && v > mx) v = mx;
        if (Math.Abs(v - l.Value) < 1e-12) return (null, direction == "up" ? "Already at its upper bound." : "Already at its lower bound.");
        return (Math.Round(v, 10), null);
    }

    /// <summary>The cap on runs and seconds a job may ask for.</summary>
    public static (int Runs, int Seconds) Caps(int? runs, int? seconds) =>
        (Math.Clamp(runs ?? 24, 1, MaxRunsCap), Math.Clamp(seconds ?? 180, 5, MaxSecondsCap));

    /// <summary>The bound on goal B for plan <paramref name="i"/> of <paramref name="n"/>, between B at the best plan for A and B at the best plan for B.</summary>
    public static double Bound(double bAtBestA, double bBest, int i, int n) =>
        bAtBestA + (bBest - bAtBestA) * i / (n - 1);

    public static bool SamePlan(double? a1, double? b1, double? a2, double? b2)
    {
        static bool Eq(double? x, double? y) => x is { } p && y is { } q && Math.Abs(p - q) <= 1e-6 * Math.Max(1, Math.Max(Math.Abs(p), Math.Abs(q)));
        return Eq(a1, a2) && Eq(b1, b2);
    }

    /// <summary>Four significant digits, rounded toward the looser side so the relaxed target stays reachable.</summary>
    public static double RoundOut(double v, string op)
    {
        if (v == 0) return 0;
        var mag = Math.Pow(10, Math.Floor(Math.Log10(Math.Abs(v))) - 3);
        return (op == "<=" ? Math.Ceiling(v / mag) : Math.Floor(v / mag)) * mag;
    }

    public static string Num(double v) => Math.Abs(v) >= 1000 ? v.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) : v.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A number with its unit the way people write it: $1,200 for a currency symbol, 85 % or 3 units for the rest.</summary>
    public static string WithUnit(double v, string? unit) =>
        string.IsNullOrEmpty(unit) ? Num(v) : unit is "$" or "€" or "£" or "¥" ? unit + Num(v) : $"{Num(v)} {unit}";

    /// <summary>
    /// Deletion filter: takes the items out one at a time and keeps an item out whenever the model is still infeasible
    /// without it. What is left cannot be made smaller: taking away any one member makes the model solvable.
    /// <paramref name="feasible"/> answers for the items still in; null = the solver gave no clear answer (stop).
    /// </summary>
    public static async Task<(List<T> Members, bool Minimal)> SmallestConflictAsync<T>(IReadOnlyList<T> items, Func<IReadOnlyList<T>, Task<bool?>> feasible) where T : notnull
    {
        var active = items.ToList();
        foreach (var it in items)
        {
            var trial = active.Where(x => !EqualityComparer<T>.Default.Equals(x, it)).ToList();
            var ok = await feasible(trial);
            if (ok == null) return (active, false);
            if (ok == false) active = trial; // still no plan without it: it is not needed to explain the conflict
        }
        return (active, true);
    }
}
