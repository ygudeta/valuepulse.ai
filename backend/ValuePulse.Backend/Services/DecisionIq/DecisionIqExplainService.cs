using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.DecisionIq;

/// <summary>
/// DecisionIQ "explain the plan": which limit moves the result (every numeric limit solved one step up and down), the
/// trade-off between two goals (several real plans), and why there is no plan (the smallest set of conflicting rules and
/// targets, with priced relaxations). Only the solvers DecisionIQ already has are used: each number is one stored run of
/// the scenario's own solver. A job is capped by runs and seconds, shows progress, can be cancelled, and a job that stops
/// early is approximate wherever it is shown. Nothing here edits a scenario; "Save as scenario" and "Try this" make copies.
/// </summary>
public sealed class DecisionIqExplainService
{
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> Live = new();
    private static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    private const string Up = "up", Down = "down";

    private readonly DecisionIqService _svc;
    private readonly ArangoGraphService _arango;
    private readonly ICurrentUserContext _user;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DecisionIqExplainService> _logger;

    public DecisionIqExplainService(DecisionIqService svc, ArangoGraphService arango, ICurrentUserContext user, IServiceScopeFactory scopes,
        ILogger<DecisionIqExplainService> logger)
    {
        _svc = svc; _arango = arango; _user = user; _scopes = scopes; _logger = logger;
    }

    // ------------------------------------------------------------------ what a run exposes

    private async Task<(DecisionRunDoc Run, DecisionScenarioDoc Scenario, TemplateSpecDto Spec)> LoadAsync(long productId, string runKey, CancellationToken ct)
    {
        var run = await _svc.GetRunAsync(productId, runKey, ct);
        var scenario = await _svc.LoadScenarioAsync(productId, run.ScenarioKey, ct);
        return (run, scenario, await _svc.GetSpecAsync(scenario.Template, ct));
    }

    private static JsonObject ObjectiveOf(DecisionScenarioDoc s) =>
        s.Objective is { ValueKind: JsonValueKind.Object } o ? JsonNode.Parse(o.GetRawText())!.AsObject() : new JsonObject { ["mode"] = "weighted" };

    private static JsonArray TargetsOf(JsonObject objective) => objective["targets"] as JsonArray ?? new JsonArray();

    private static JsonObject WithTargets(JsonObject objective, IEnumerable<JsonNode?> targets)
    {
        var o = JsonNode.Parse(objective.ToJsonString())!.AsObject();
        o["targets"] = new JsonArray(targets.Select(t => t == null ? null : JsonNode.Parse(t.ToJsonString())).ToArray());
        return o;
    }

    /// <summary>The numeric limits of the run's scenario that can be moved, the goals a trade-off can use, and what could conflict.</summary>
    public async Task<ExplainLimits> GetLimitsAsync(long productId, string runKey, CancellationToken ct)
    {
        var (run, scenario, spec) = await LoadAsync(productId, runKey, ct);
        var result = new ExplainLimits { Unit = DecisionIqService.Str(run.Result, "objective", "unit") };
        var specParams = spec.Params.ToDictionary(p => p.GetProperty("name").GetString() ?? "", p => p);
        if (run.Result is { } res && res.TryGetProperty("params", out var ps) && ps.ValueKind == JsonValueKind.Array)
            foreach (var p in ps.EnumerateArray())
            {
                var name = p.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (!specParams.TryGetValue(name, out var sp)) continue;
                var type = sp.TryGetProperty("type", out var t) ? t.GetString() : "";
                var group = p.TryGetProperty("group", out var g) ? g.GetString() : "";
                if (type is not ("number" or "integer") || group == "solver") continue;
                if (!p.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Number) continue;
                result.Limits.Add(new ExplainLimit
                {
                    Id = "param:" + name, Kind = "param", Label = p.TryGetProperty("label", out var l) ? l.GetString() ?? name : name,
                    Value = v.GetDouble(), Unit = p.TryGetProperty("unit", out var u) ? u.GetString() : null,
                    Min = sp.TryGetProperty("min", out var mn) && mn.ValueKind == JsonValueKind.Number ? mn.GetDouble() : null,
                    Max = sp.TryGetProperty("max", out var mx) && mx.ValueKind == JsonValueKind.Number ? mx.GetDouble() : null,
                    Integer = type == "integer",
                });
            }
        var goals = spec.Objectives.ToDictionary(o => o.Name);
        var targets = TargetsOf(ObjectiveOf(scenario));
        result.Targets = targets.Count;
        for (var i = 0; i < targets.Count; i++)
        {
            if (targets[i] is not JsonObject t || t["value"] is not JsonValue tv || !tv.TryGetValue<double>(out var value)) continue;
            var kpi = t["kpi"]?.GetValue<string>() ?? "";
            var g = goals.GetValueOrDefault(kpi);
            result.Limits.Add(new ExplainLimit
            {
                Id = "target:" + i, Kind = "target", Value = value, Unit = g?.Unit,
                Label = $"Target: {g?.Label ?? kpi} {(t["op"]?.GetValue<string>() == ">=" ? "at least" : "at most")}",
            });
        }
        foreach (var r in await _svc.ApplyingRulesAsync(scenario, spec))
        {
            if (r.Severity != "soft") result.HardRules++;
            if (r.Params is not { ValueKind: JsonValueKind.Object } rp || rp.TryGetProperty("limitFrom", out _)) continue;
            if (!rp.TryGetProperty("limit", out var lim) || lim.ValueKind != JsonValueKind.Number) continue;
            var pct = r.Kind is "min_fill_rate" or "max_source_share" or "max_capacity_utilization";
            result.Limits.Add(new ExplainLimit
            {
                Id = "rule:" + r.Id, Kind = "rule", Label = $"Rule: {r.Name}", Value = lim.GetDouble(), Unit = pct ? "%" : null,
                Min = 0, Max = pct ? 100 : null,
            });
        }
        result.Goals = spec.Objectives.Select(o => new ExplainGoal { Name = o.Name, Label = o.Label, Sense = o.Sense, Unit = o.Unit }).ToList();
        return result;
    }

    // ------------------------------------------------------------------ jobs: start, read, cancel

    public async Task<DecisionExplainJob> StartAsync(long productId, string runKey, ExplainStartRequest req, ClaimsPrincipal principal, CancellationToken ct)
    {
        var (run, scenario, spec) = await LoadAsync(productId, runKey, ct);
        var kind = req.Kind;
        if (kind is not (DecisionExplainJob.Sensitivity or DecisionExplainJob.TradeOff or DecisionExplainJob.Conflict))
            throw new DecisionIqException(400, "Choose what to explain: what moves the result, the trade-off, or why there is no plan.");
        var hasPlan = run.Status is "optimal" or "feasible";
        if (kind == DecisionExplainJob.Conflict ? run.Status != "infeasible" : !hasPlan)
            throw new DecisionIqException(409, kind == DecisionExplainJob.Conflict
                ? "This run has a plan, so there is no conflict to explain."
                : "This run has no plan to explain. Open a run that solved, or use \"Why no plan\" on this one.");
        var (maxRuns, maxSeconds) = ExplainPlanner.Caps(req.MaxRuns, req.MaxSeconds);
        var who = await _svc.WhoAsync(ct);
        var job = new DecisionExplainJob
        {
            Key = Guid.NewGuid().ToString("N")[..16], ProductId = productId.ToString(), CompanyId = _user.CompanyId, Kind = kind,
            ScenarioKey = scenario.Key, ScenarioName = scenario.Name, BaseRunKey = run.Key, Status = DecisionExplainJob.Running,
            By = who.Name, ById = who.Id, StartedAt = DateTime.UtcNow, Solver = scenario.Options.Solver,
            ObjectiveLabel = DecisionIqService.Str(run.Result, "objective", "label"), Unit = DecisionIqService.Str(run.Result, "objective", "unit"),
            Sense = DecisionIqService.Str(run.Result, "objective", "sense"),
            Settings = new ExplainSettings { MaxRuns = maxRuns, MaxSeconds = maxSeconds, StepPct = Math.Clamp(req.StepPct ?? 10, 0.1, 100) },
        };
        if (kind == DecisionExplainJob.Sensitivity)
        {
            var limits = await GetLimitsAsync(productId, runKey, ct);
            var chosen = (req.Limits is { Count: > 0 } ? limits.Limits.Where(l => req.Limits.Contains(l.Id)) : limits.Limits).ToList();
            if (chosen.Count == 0) throw new DecisionIqException(400, "Choose at least one limit to move.");
            job.Settings.Limits = chosen.Select(l => l.Id).ToList();
            job.Planned = 1 + 2 * chosen.Count;
        }
        else if (kind == DecisionExplainJob.TradeOff)
        {
            var a = spec.Objectives.FirstOrDefault(o => o.Name == req.GoalA);
            var b = spec.Objectives.FirstOrDefault(o => o.Name == req.GoalB);
            if (a == null || b == null || a.Name == b.Name) throw new DecisionIqException(400, "Choose two different goals, for example cost and service.");
            job.Settings.GoalA = a.Name; job.Settings.GoalB = b.Name;
            job.Settings.Plans = Math.Clamp(req.Plans ?? 5, 2, 9);
            job.Planned = job.Settings.Plans;
        }
        else job.Planned = 1;
        await _svc.EnsureCollectionsAsync();
        await Save(job);
        var cts = new CancellationTokenSource();
        Live[job.Key] = cts;
        DecisionIqExplainHost.Scopes ??= _scopes;
        // the job outlives this request: it runs on its own scope, as the same person
        using (ExecutionContext.SuppressFlow())
            _ = Task.Run(() => RunInBackgroundAsync(job.Key, principal, cts));
        return job;
    }

    private static async Task RunInBackgroundAsync(string jobKey, ClaimsPrincipal principal, CancellationTokenSource cts)
    {
        // resolved by hand: this is the one place a request's work carries on without a request
        var scopes = DecisionIqExplainHost.Scopes;
        if (scopes == null) return;
        using var scope = scopes.CreateScope();
        CurrentUserContext.HubUser.Value = principal;
        var me = ActivatorUtilities.CreateInstance<DecisionIqExplainService>(scope.ServiceProvider);
        try
        {
            await me.ExecuteAsync(jobKey, cts.Token);
        }
        catch (Exception ex)
        {
            me._logger.LogError(ex, "DecisionIQ explain job {Job} failed.", jobKey);
            await me.FailAsync(jobKey, ex.Message);
        }
        finally
        {
            Live.TryRemove(jobKey, out _);
            cts.Dispose();
        }
    }

    public async Task<DecisionExplainJob> GetJobAsync(long productId, string jobKey, CancellationToken ct)
    {
        await _svc.EnsureCollectionsAsync();
        var docs = await _arango.QueryAsync<DecisionExplainJob>("FOR j IN @@c FILTER j._key == @k AND j.productId == @p AND j.companyId == @co RETURN j",
            new Dictionary<string, object> { { "@c", DecisionIqService.ExplainCollection }, { "k", jobKey }, { "p", productId.ToString() }, { "co", _user.CompanyId } });
        var job = docs.FirstOrDefault() ?? throw new DecisionIqException(404, "Explain job not found.");
        if (job.Status == DecisionExplainJob.Running)
        {
            job.SecondsUsed = Math.Round((DateTime.UtcNow - job.StartedAt).TotalSeconds, 1);
            if (!Live.ContainsKey(job.Key) && (DateTime.UtcNow - job.StartedAt).TotalSeconds > 20)
            {
                // the service restarted while it ran: what it had is kept and marked approximate
                job.Status = DecisionExplainJob.Stopped; job.StopReason = "interrupted"; job.Approximate = true; job.FinishedAt = DateTime.UtcNow;
                await Save(job);
            }
        }
        return job;
    }

    /// <summary>Jobs started from a run, newest first (without their runs' details).</summary>
    public async Task<List<DecisionExplainJob>> ListJobsAsync(long productId, string runKey, CancellationToken ct)
    {
        await _svc.EnsureCollectionsAsync();
        var jobs = await _arango.QueryAsync<DecisionExplainJob>(
            "FOR j IN @@c FILTER j.baseRunKey == @r AND j.productId == @p AND j.companyId == @co SORT j.startedAt DESC LIMIT 10 RETURN j",
            new Dictionary<string, object> { { "@c", DecisionIqService.ExplainCollection }, { "r", runKey }, { "p", productId.ToString() }, { "co", _user.CompanyId } });
        foreach (var j in jobs.Where(j => j.Status == DecisionExplainJob.Running))
            j.SecondsUsed = Math.Round((DateTime.UtcNow - j.StartedAt).TotalSeconds, 1);
        return jobs;
    }

    /// <summary>No further solver run starts after this; the run in progress finishes and the partial result is kept.</summary>
    public async Task<DecisionExplainJob> CancelAsync(long productId, string jobKey, CancellationToken ct)
    {
        var job = await GetJobAsync(productId, jobKey, ct);
        if (job.Status != DecisionExplainJob.Running) return job;
        if (Live.TryGetValue(jobKey, out var cts))
        {
            job.Phase = "Cancelling: the run in progress finishes, nothing new starts.";
            await Save(job);
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
        return job;
    }

    private async Task FailAsync(string jobKey, string message)
    {
        var docs = await _arango.QueryAsync<DecisionExplainJob>("FOR j IN @@c FILTER j._key == @k RETURN j",
            new Dictionary<string, object> { { "@c", DecisionIqService.ExplainCollection }, { "k", jobKey } });
        if (docs.FirstOrDefault() is not { } job) return;
        job.Status = DecisionExplainJob.Failed; job.Error = message; job.Approximate = true; job.FinishedAt = DateTime.UtcNow; job.Phase = null;
        await Save(job);
    }

    private Task Save(DecisionExplainJob job)
    {
        job.SecondsUsed = Math.Round((DateTime.UtcNow - job.StartedAt).TotalSeconds, 1);
        return _arango.UpsertVertexAsync(DecisionIqService.ExplainCollection, job.Key, job);
    }

    // ------------------------------------------------------------------ the job itself

    private sealed class Ctx
    {
        public required DecisionExplainJob Job { get; init; }
        public required DecisionScenarioDoc Scenario { get; init; }
        public required TemplateSpecDto Spec { get; init; }
        public required DecisionRunDoc Base { get; init; }
        public required CancellationToken Ct { get; init; }
        public bool Stopped { get; set; }
    }

    private async Task ExecuteAsync(string jobKey, CancellationToken ct)
    {
        var docs = await _arango.QueryAsync<DecisionExplainJob>("FOR j IN @@c FILTER j._key == @k RETURN j",
            new Dictionary<string, object> { { "@c", DecisionIqService.ExplainCollection }, { "k", jobKey } });
        var job = docs.First();
        var (run, scenario, spec) = await LoadAsync(long.Parse(job.ProductId), job.BaseRunKey, CancellationToken.None);
        var c = new Ctx { Job = job, Scenario = scenario, Spec = spec, Base = run, Ct = ct };
        switch (job.Kind)
        {
            case DecisionExplainJob.Sensitivity: await SensitivityAsync(c); break;
            case DecisionExplainJob.TradeOff: await TradeOffAsync(c); break;
            default: await ConflictAsync(c); break;
        }
        if (job.Status == DecisionExplainJob.Failed) return;
        job.StopReason = c.Stopped ? job.StopReason : null;
        job.Status = job.StopReason switch { null => DecisionExplainJob.Done, "cancelled" => DecisionExplainJob.Cancelled, _ => DecisionExplainJob.Stopped };
        if (job.StopReason != null) job.Approximate = true;
        job.Phase = null; job.FinishedAt = DateTime.UtcNow;
        await Save(job);
    }

    /// <summary>One solve for the job, or null when the cap, the time limit or a cancel says no more runs start.</summary>
    private async Task<DecisionRunDoc?> NextRunAsync(Ctx c, RunOverrides ov)
    {
        var job = c.Job;
        if (c.Stopped) return null;
        string? why = null;
        if (c.Ct.IsCancellationRequested) why = "cancelled";
        else if (job.RunsDone >= job.Settings.MaxRuns) why = "cap";
        else if ((DateTime.UtcNow - job.StartedAt).TotalSeconds >= job.Settings.MaxSeconds) why = "time";
        if (why != null)
        {
            c.Stopped = true; job.StopReason = why;
            return null;
        }
        ov.JobKey = job.Key; ov.BaseRunKey = job.BaseRunKey; ov.Kind = job.Kind;
        job.Phase = $"Solving {job.RunsDone + 1} of {job.Planned}: {ov.Label}";
        await Save(job);
        var run = await _svc.RunVariantAsync(c.Scenario, ov);
        job.RunsDone++;
        if (run.Status == "feasible") job.Approximate = true; // a solve that stopped at its own limit is not a proven best
        await Save(job);
        return run;
    }

    private static string Outcome(DecisionRunDoc r) => r.Status switch { "optimal" or "feasible" => "done", "infeasible" => "infeasible", _ => "failed" };
    private static double? ObjectiveOf(DecisionRunDoc r) => DecisionIqService.Num(r.Result, "objective", "optimized");
    private static double? Kpi(DecisionRunDoc r, string kpi) => DecisionIqService.Num(r.Result, "objectiveReport", "kpis", kpi);

    // ---- what moves the result

    private async Task SensitivityAsync(Ctx c)
    {
        var job = c.Job;
        var limits = (await GetLimitsAsync(long.Parse(job.ProductId), job.BaseRunKey, CancellationToken.None)).Limits.ToDictionary(l => l.Id);
        var objective = ObjectiveOf(c.Scenario);
        foreach (var id in job.Settings.Limits.Where(limits.ContainsKey))
            foreach (var dir in new[] { Up, Down })
            {
                var l = limits[id];
                var (value, skip) = ExplainPlanner.Step(l, dir, job.Settings.StepPct);
                job.Items.Add(new ExplainItem
                {
                    Id = $"{id}:{dir}", LimitId = id, Label = l.Label, Kind = l.Kind, Direction = dir, BaseValue = l.Value, NewValue = value, Unit = l.Unit,
                    Status = value == null ? "skipped" : "pending", Note = skip,
                });
            }
        job.Planned = 1 + job.Items.Count(i => i.Status == "pending");
        var reference = await NextRunAsync(c, new RunOverrides { Label = "Reference: the scenario as saved" });
        if (reference == null) return;
        if (Outcome(reference) != "done")
        {
            job.Status = DecisionExplainJob.Failed; job.Error = "The scenario did not solve as saved, so there is nothing to compare against: " + (reference.Error ?? reference.Status);
            job.FinishedAt = DateTime.UtcNow; job.Phase = null;
            await Save(job);
            return;
        }
        var refObjective = ObjectiveOf(reference);
        job.Reference = new ExplainReference { RunKey = reference.Key, Objective = refObjective, ShownObjective = ObjectiveOf(c.Base) };
        job.ObjectiveLabel = DecisionIqService.Str(reference.Result, "objective", "label") ?? job.ObjectiveLabel;
        job.Unit = DecisionIqService.Str(reference.Result, "objective", "unit") ?? job.Unit;
        job.Sense = DecisionIqService.Str(reference.Result, "objective", "sense") ?? job.Sense;
        await Save(job);
        foreach (var item in job.Items.Where(i => i.Status == "pending"))
        {
            var l = limits[item.LimitId];
            var ov = new RunOverrides { Label = $"{l.Label} {(item.Direction == Up ? "+" : "−")}{ExplainPlanner.Num(job.Settings.StepPct)}% → {ExplainPlanner.Num(item.NewValue!.Value)}{(l.Unit == null ? "" : " " + l.Unit)}" };
            var v = item.NewValue!.Value;
            if (l.Kind == "param") ov.Params[l.Id["param:".Length..]] = v;
            else if (l.Kind == "rule") ov.RuleLimits[l.Id["rule:".Length..]] = v;
            else
            {
                var idx = int.Parse(l.Id["target:".Length..]);
                var o = JsonNode.Parse(objective.ToJsonString())!.AsObject();
                ((JsonObject)TargetsOf(o)[idx]!)["value"] = v;
                ov.Objective = o;
            }
            var run = await NextRunAsync(c, ov);
            if (run == null) break;
            item.RunKey = run.Key; item.SolverUsed = DecisionIqService.Str(run.Result, "stats", "solver");
            item.Status = Outcome(run);
            item.Approximate = run.Status == "feasible";
            if (item.Status == "done")
            {
                item.Objective = ObjectiveOf(run);
                item.Effect = item.Objective - refObjective;
            }
            else item.Note = item.Status == "infeasible" ? "No plan exists at this value." : run.Error ?? "The run failed.";
            await Save(job);
        }
    }

    // ---- trade-off

    private async Task TradeOffAsync(Ctx c)
    {
        var job = c.Job;
        var a = c.Spec.Objectives.First(o => o.Name == job.Settings.GoalA);
        var b = c.Spec.Objectives.First(o => o.Name == job.Settings.GoalB);
        var n = job.Settings.Plans;
        var baseObj = ObjectiveOf(c.Scenario);
        var targets = TargetsOf(baseObj).ToList();
        var op = b.Sense == "max" ? ">=" : "<=";
        for (var i = 0; i < n; i++)
        {
            var t = n == 1 ? 0 : (double)i / (n - 1);
            job.Points.Add(new TradePoint
            {
                Index = i, WeightB = Math.Round(t, 4),
                Label = i == 0 ? $"Best for {a.Label}" : i == n - 1 ? $"Best for {b.Label}" : $"Plan {i + 1} of {n}",
            });
        }
        await Save(job);

        JsonObject Config(string kpi, JsonNode? extra) => WithTargets(new JsonObject { ["mode"] = "single", ["kpi"] = kpi }, extra == null ? targets : targets.Append(extra));

        async Task<bool> Solve(TradePoint p, JsonObject config)
        {
            var run = await NextRunAsync(c, new RunOverrides { Label = p.Label + (p.Bound is { } bd ? $" ({b.Label} {(op == ">=" ? "at least" : "at most")} {ExplainPlanner.Num(bd)})" : ""), Objective = config });
            if (run == null) return false;
            p.RunKey = run.Key; p.Status = Outcome(run); p.Approximate = run.Status == "feasible";
            p.ObjectiveConfig = JsonDocument.Parse(config.ToJsonString()).RootElement.Clone();
            if (p.Status == "done") { p.GoalA = Kpi(run, a.Name); p.GoalB = Kpi(run, b.Name); p.Objective = ObjectiveOf(run); }
            await Save(job);
            return true;
        }

        var first = job.Points[0];
        if (!await Solve(first, Config(a.Name, null)) || first.Status != "done") return;
        var last = job.Points[n - 1];
        if (!await Solve(last, Config(b.Name, null)) || last.Status != "done") return;
        // the two ends are the same plan: there is no trade-off between these goals, one plan is best for both
        var flat = ExplainPlanner.SamePlan(first.GoalA, first.GoalB, last.GoalA, last.GoalB) || first.GoalB is not { } b0 || last.GoalB is not { } b1 || Math.Abs(b0 - b1) < 1e-9;
        if (flat)
        {
            foreach (var p in job.Points.Skip(1).Take(n - 2)) { p.Status = "skipped"; p.Duplicate = true; }
            if (last.GoalA is { } la && first.GoalA is { } fa && Math.Abs(la - fa) < 1e-9 * Math.Max(1, Math.Abs(fa))) last.Duplicate = true;
            job.Planned = Math.Min(job.Planned, 2);
            await Save(job);
            return;
        }
        for (var i = 1; i < n - 1; i++)
        {
            var p = job.Points[i];
            p.Bound = Math.Round(ExplainPlanner.Bound(first.GoalB!.Value, last.GoalB!.Value, i, n), 6);
            var extra = new JsonObject { ["kpi"] = b.Name, ["op"] = op, ["value"] = p.Bound };
            if (!await Solve(p, Config(a.Name, extra))) break;
            // equal goal values to an earlier plan: the same plan again, drawn once
            p.Duplicate = job.Points.Take(i).Any(q => q.Status == "done" && !q.Duplicate && ExplainPlanner.SamePlan(q.GoalA, q.GoalB, p.GoalA, p.GoalB));
        }
        if (job.Points[n - 1].Status == "done" && job.Points.Take(n - 1).Any(q => q.Status == "done" && !q.Duplicate && ExplainPlanner.SamePlan(q.GoalA, q.GoalB, job.Points[n - 1].GoalA, job.Points[n - 1].GoalB)))
            job.Points[n - 1].Duplicate = true;
        await Save(job);
    }

    // ---- why there is no plan

    private async Task ConflictAsync(Ctx c)
    {
        var job = c.Job;
        var objective = ObjectiveOf(c.Scenario);
        var targets = TargetsOf(objective).ToList();
        var hard = (await _svc.ApplyingRulesAsync(c.Scenario, c.Spec)).Where(r => r.Severity != "soft").ToList();
        var labels = c.Spec.Objectives.ToDictionary(o => o.Name);
        var result = new ConflictResult();
        job.ConflictResult = result;
        var items = targets.Select((_, i) => "t:" + i).Concat(hard.Select(r => "r:" + r.Id)).ToList();
        job.Planned = items.Count;
        if (items.Count == 0)
        {
            result.Minimal = true;
            result.Note = "No target or hard rule is set, so nothing can be named: the data and the model alone have no plan. Check the data checks and the run's steps.";
            return;
        }

        RunOverrides Subset(IEnumerable<string> keep, string label)
        {
            var k = keep.ToHashSet();
            var ov = new RunOverrides { Label = label };
            ov.Objective = WithTargets(objective, targets.Where((_, i) => k.Contains("t:" + i)));
            foreach (var r in hard.Where(r => !k.Contains("r:" + r.Id))) ov.DisabledRules.Add(r.Id);
            return ov;
        }
        string Name(string key) => key[0] == 't' ? TargetText(targets[int.Parse(key[2..])], labels) : $"rule \"{hard.First(r => "r:" + r.Id == key).Name}\"";

        var (members, minimal) = await ExplainPlanner.SmallestConflictAsync<string>(items, async trial =>
        {
            var removed = items.Where(x => !trial.Contains(x)).Select(Name).ToList();
            var run = await NextRunAsync(c, Subset(trial, removed.Count == 0 ? "All rules and targets" : "Without " + string.Join(" and ", removed)));
            if (run == null) return null;
            return Outcome(run) switch { "done" => true, "infeasible" => false, _ => (bool?)null };
        });
        result.Minimal = minimal;
        foreach (var m in members)
        {
            var member = new ConflictMember { Type = m[0] == 't' ? "target" : "rule", Text = m[0] == 't' ? TargetText(targets[int.Parse(m[2..])], labels) : $"Rule \"{hard.First(r => "r:" + r.Id == m).Name}\"" + (string.IsNullOrWhiteSpace(hard.First(r => "r:" + r.Id == m).Citation) ? "" : $" ({hard.First(r => "r:" + r.Id == m).Citation})") };
            if (m[0] == 't') member.TargetIndex = int.Parse(m[2..]); else member.RuleId = m[2..];
            result.Members.Add(member);
        }
        if (members.Count == 0) result.Note = "Without any target or hard rule the model still has no plan, so the cause is in the data or the model itself.";
        job.Planned = job.RunsDone + members.Count(m => m[0] == 't') * 2 + members.Count(m => m[0] == 'r');
        await Save(job);
        if (!minimal) return;

        foreach (var m in members)
        {
            if (m[0] == 'r')
            {
                var rule = hard.First(r => "r:" + r.Id == m);
                var ov = new RunOverrides { Label = $"Rule \"{rule.Name}\" switched off", Objective = JsonNode.Parse(objective.ToJsonString())!.AsObject() };
                ov.DisabledRules.Add(rule.Id);
                var run = await NextRunAsync(c, ov);
                if (run == null) return;
                if (Outcome(run) != "done") continue;
                result.Relaxations.Add(new Relaxation
                {
                    Index = result.Relaxations.Count, Type = "disable_rule", RuleId = rule.Id, RunKey = run.Key, Cost = ObjectiveOf(run),
                    Unit = DecisionIqService.Str(run.Result, "objective", "unit"), Text = $"Switch off the rule \"{rule.Name}\" for this scenario",
                });
            }
            else
            {
                var idx = int.Parse(m[2..]);
                var t = (JsonObject)targets[idx]!;
                var kpi = t["kpi"]!.GetValue<string>();
                var op = t["op"]?.GetValue<string>() ?? "<=";
                var from = t["value"]!.GetValue<double>();
                var goal = labels.GetValueOrDefault(kpi);
                // only a target on a KPI that can be pushed in its own better direction has a nearest workable value
                if (goal == null || !((op == "<=" && goal.Sense == "min") || (op == ">=" && goal.Sense == "max"))) continue;
                var probeCfg = WithTargets(new JsonObject { ["mode"] = "single", ["kpi"] = kpi }, targets.Where((_, i) => i != idx));
                var probe = await NextRunAsync(c, new RunOverrides { Label = $"Best reachable {goal.Label} without this target", Objective = probeCfg });
                if (probe == null) return;
                if (Outcome(probe) != "done" || Kpi(probe, kpi) is not { } reachable) continue;
                var to = ExplainPlanner.RoundOut(reachable, op);
                var relaxed = JsonNode.Parse(objective.ToJsonString())!.AsObject();
                ((JsonObject)TargetsOf(relaxed)[idx]!)["value"] = to;
                var verify = await NextRunAsync(c, new RunOverrides { Label = $"{goal.Label} {(op == "<=" ? "at most" : "at least")} {ExplainPlanner.Num(to)}", Objective = relaxed });
                if (verify == null) return;
                if (Outcome(verify) != "done") continue;
                result.Relaxations.Add(new Relaxation
                {
                    Index = result.Relaxations.Count, Type = "relax_target", TargetIndex = idx, From = from, To = to, RunKey = verify.Key, Cost = ObjectiveOf(verify),
                    Unit = DecisionIqService.Str(verify.Result, "objective", "unit"),
                    Text = $"Allow {goal.Label} {(op == "<=" ? "up to" : "down to")} {ExplainPlanner.WithUnit(to, goal.Unit)} instead of {ExplainPlanner.WithUnit(from, goal.Unit)}",
                });
            }
            job.Unit = result.Relaxations.LastOrDefault()?.Unit ?? job.Unit;
            await Save(job);
        }
    }

    private static string TargetText(JsonNode? t, Dictionary<string, TemplateObjectiveDto> labels)
    {
        var kpi = t?["kpi"]?.GetValue<string>() ?? "";
        var g = labels.GetValueOrDefault(kpi);
        return $"{g?.Label ?? kpi} {(t?["op"]?.GetValue<string>() == ">=" ? "at least" : "at most")} {ExplainPlanner.WithUnit(t?["value"]?.GetValue<double>() ?? 0, g?.Unit)}";
    }

    // ------------------------------------------------------------------ copies: save a trade-off point, try a relaxation

    public sealed class CopyResult
    {
        [System.Text.Json.Serialization.JsonPropertyName("scenarioKey")] public string ScenarioKey { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("scenarioName")] public string ScenarioName { get; set; } = "";
        [System.Text.Json.Serialization.JsonPropertyName("runKey")] public string? RunKey { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("runStatus")] public string? RunStatus { get; set; }
        [System.Text.Json.Serialization.JsonPropertyName("approximate")] public bool Approximate { get; set; }
    }

    /// <summary>"Save as scenario" on a trade-off point: a new scenario whose objective reproduces the point, solved once.</summary>
    public async Task<CopyResult> SavePointAsync(long productId, string jobKey, int index, CancellationToken ct)
    {
        var job = await GetJobAsync(productId, jobKey, ct);
        if (job.Kind != DecisionExplainJob.TradeOff) throw new DecisionIqException(400, "Only a trade-off plan can be saved as a scenario.");
        var p = job.Points.FirstOrDefault(x => x.Index == index) ?? throw new DecisionIqException(404, "That plan is not on the curve.");
        if (p.Status != "done" || p.ObjectiveConfig is not { } cfg) throw new DecisionIqException(409, "That plan has no solution to save.");
        var source = await _svc.LoadScenarioAsync(productId, job.ScenarioKey, ct);
        if (p.SavedScenarioKey != null)
            return new CopyResult { ScenarioKey = p.SavedScenarioKey, ScenarioName = (await _svc.LoadScenarioAsync(productId, p.SavedScenarioKey, ct)).Name, RunKey = p.SavedRunKey, Approximate = job.Approximate };
        var spec = await _svc.GetSpecAsync(source.Template, ct);
        var a = spec.Objectives.First(o => o.Name == job.Settings.GoalA);
        var b = spec.Objectives.First(o => o.Name == job.Settings.GoalB);
        var wb = (int)Math.Round(p.WeightB * 100);
        var name = $"Trade-off: {a.Label} {100 - wb}% · {b.Label} {wb}% (plan {index + 1} of {job.Settings.Plans}){(job.Approximate ? " · approximate" : "")}";
        var description = $"Plan {index + 1} of {job.Settings.Plans} on the {a.Label} / {b.Label} trade-off of \"{source.Name}\". Weights: {100 - wb}% toward the best {a.Label}, {wb}% toward the best {b.Label}."
                          + (p.Bound is { } bd ? $" Best {a.Label} that still keeps {b.Label} {(b.Sense == "max" ? "at least" : "at most")} {ExplainPlanner.Num(bd)}." : "")
                          + (job.Approximate ? " Approximate: the job that found it stopped early." : "");
        var copy = await _svc.CopyScenarioAsync(source, name, description, JsonNode.Parse(cfg.GetRawText())!.AsObject(), null, job.Approximate);
        var run = await _svc.RunAsync(productId, copy.Key, ct);
        p.SavedScenarioKey = copy.Key; p.SavedRunKey = run.Key;
        await Save(job);
        return new CopyResult { ScenarioKey = copy.Key, ScenarioName = copy.Name, RunKey = run.Key, RunStatus = run.Status, Approximate = job.Approximate };
    }

    /// <summary>"Try this": a copy of the scenario with one relaxation applied, solved. The original is only read.</summary>
    public async Task<CopyResult> TryRelaxationAsync(long productId, string jobKey, int index, CancellationToken ct)
    {
        var job = await GetJobAsync(productId, jobKey, ct);
        if (job.Kind != DecisionExplainJob.Conflict || job.ConflictResult?.Relaxations.FirstOrDefault(r => r.Index == index) is not { } rel)
            throw new DecisionIqException(404, "That suggestion is not on this run.");
        var source = await _svc.LoadScenarioAsync(productId, job.ScenarioKey, ct);
        if (rel.TriedScenarioKey != null)
            return new CopyResult { ScenarioKey = rel.TriedScenarioKey, ScenarioName = (await _svc.LoadScenarioAsync(productId, rel.TriedScenarioKey, ct)).Name, RunKey = rel.TriedRunKey };
        var objective = ObjectiveOf(source);
        string[]? off = null;
        if (rel.Type == "relax_target" && rel.TargetIndex is { } ti && rel.To is { } to && ti < TargetsOf(objective).Count)
            ((JsonObject)TargetsOf(objective)[ti]!)["value"] = to;
        else if (rel.Type == "disable_rule" && rel.RuleId != null) off = new[] { rel.RuleId };
        else throw new DecisionIqException(409, "That suggestion can't be applied to the scenario as it is now.");
        var copy = await _svc.CopyScenarioAsync(source, $"{source.Name} · copy: {rel.Text}", $"Copy of \"{source.Name}\" made by \"Try this\": {rel.Text}. The original scenario is unchanged.", objective, off, job.Approximate);
        var run = await _svc.RunAsync(productId, copy.Key, ct);
        rel.TriedScenarioKey = copy.Key; rel.TriedRunKey = run.Key;
        await Save(job);
        return new CopyResult { ScenarioKey = copy.Key, ScenarioName = copy.Name, RunKey = run.Key, RunStatus = run.Status };
    }
}

/// <summary>Holds the root scope factory so a job can carry on after the request that started it has ended.</summary>
public static class DecisionIqExplainHost
{
    public static IServiceScopeFactory? Scopes { get; set; }
}
