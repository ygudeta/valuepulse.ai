using System.Collections.Concurrent;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ValuePulse.Backend.Repository;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Hubs;

/// <summary>Raised for a request the person can fix (shown to them as is).</summary>
public sealed class EvalRequestException : Exception
{
    public int Status { get; }
    public EvalRequestException(string message, int status = 400) : base(message) => Status = status;
}

/// <summary>
/// Answer accuracy evals: a product's questions with their expected answer are re-asked through the full agent, on demand
/// or on a schedule, and each run is kept (latest 90) so the pass rate over time and the changes between runs can be seen.
/// Everything is keyed by company and product.
/// </summary>
public sealed class PulseIqEvalService
{
    public const string RunCollection = "PulseIqEvalRuns";
    public const string ScheduleCollection = "PulseIqEvalSchedules";
    /// <summary>A run that has not finished after this long no longer blocks a new one (the process was restarted).</summary>
    private static readonly TimeSpan StaleRun = TimeSpan.FromMinutes(45);
    private static readonly ConcurrentDictionary<long, DateTime> Running = new();

    private readonly ArangoGraphService _graph;
    private readonly PulseIqFeedbackService _feedback;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PulseIqEvalService> _logger;

    public PulseIqEvalService(ArangoGraphService graph, PulseIqFeedbackService feedback, IServiceScopeFactory scopes, ILogger<PulseIqEvalService> logger)
    {
        _graph = graph;
        _feedback = feedback;
        _scopes = scopes;
        _logger = logger;
    }

    // ---------------------------------------------------------------- questions

    public async Task<BenchmarkItemDoc> AddQuestionAsync(BenchmarkItemDoc item, string? feedbackKey)
    {
        var existing = await _feedback.ListBenchmarkAsync(item.CompanyId, item.ProductId);
        var problem = PulseIqEvalLogic.ValidateQuestion(item, existing.Count);
        if (problem != null) throw new EvalRequestException(problem);
        var type = PulseIqEvalLogic.TypeOf(item);
        item.Expectation = type;
        if (type == "value") { item.Tolerance ??= 0; item.ToleranceMode ??= "absolute"; }
        if (type != "sql") item.GroundTruthSql = null;
        if (type == "sql") item.GroundTruthSql = item.GroundTruthSql!.Trim();
        return await _feedback.AddBenchmarkAsync(item, feedbackKey);
    }

    // ---------------------------------------------------------------- runs

    public async Task<List<EvalRunDoc>> ListRunsAsync(long companyId, long productId)
    {
        await _graph.EnsureDocumentCollectionAsync(RunCollection);
        var runs = await _graph.QueryAsync<EvalRunDoc>(
            "FOR r IN @@c FILTER r.companyId == @company AND r.productId == @product SORT r.startedAt DESC LIMIT @limit RETURN r",
            new Dictionary<string, object> { { "@c", RunCollection }, { "company", companyId }, { "product", productId }, { "limit", PulseIqEvalLogic.MaxRuns } });
        return runs.Where(r => PulseIqEvalLogic.Belongs(r.CompanyId, r.ProductId, companyId, productId)).ToList();
    }

    public async Task<EvalRunDoc?> GetRunAsync(long companyId, long productId, string key) =>
        (await ListRunsAsync(companyId, productId)).FirstOrDefault(r => r.Key == key);

    /// <summary>Starts a run in the background and returns it (status running). Refused while another run of the product is going.</summary>
    public async Task<EvalRunDoc> StartRunAsync(long companyId, long productId, ClaimsPrincipal user, string trigger)
    {
        var items = await _feedback.ListBenchmarkAsync(companyId, productId);
        if (items.Count == 0) throw new EvalRequestException("Add at least one eval question before running.");
        if (!TryLock(productId)) throw new EvalRequestException("A run for this data product is already in progress. Wait for it to finish.", 409);
        // from here the lock is ours: the background task releases it when the run ends, and so do the failures below
        try
        {
            var runs = await ListRunsAsync(companyId, productId);
            if (runs.Any(r => r.Status == "running" && DateTime.UtcNow - r.StartedAt < StaleRun))
                throw new EvalRequestException("A run for this data product is already in progress. Wait for it to finish.", 409);

            var userId = long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : 0;
            var run = new EvalRunDoc
            {
                Key = Guid.NewGuid().ToString("N"), CompanyId = companyId, ProductId = productId, Trigger = trigger, StartedBy = userId,
                StartedAt = DateTime.UtcNow, Status = "running",
                Results = items.Select(i => new EvalResultDoc { QuestionKey = i.Key ?? "", Question = i.Question, Expectation = PulseIqEvalLogic.TypeOf(i), Status = "running" }).ToList(),
            };
            PulseIqEvalLogic.Tally(run);
            await _graph.UpsertVertexAsync(RunCollection, run.Key, run);
            try { foreach (var i in items) await _feedback.SetStatusAsync(i.Key!, "running", null, null, null); }
            catch { await AbandonAsync(run); throw; }

            var principal = new ClaimsPrincipal(user.Identities.Select(x => x.Clone()));
            _ = Task.Run(async () =>
            {
                try { await ExecuteRunAsync(run, items, principal); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Eval run {Key} failed.", run.Key);
                    await AbandonAsync(run);
                }
                finally { Running.TryRemove(productId, out _); }
            });
            return run;
        }
        catch
        {
            Running.TryRemove(productId, out _);
            throw;
        }
    }

    /// <summary>Closes a run that broke, so it is not left "running" in the history or on the questions.</summary>
    private async Task AbandonAsync(EvalRunDoc run)
    {
        var left = run.Results.Where(r => r.Status == "running").ToList();
        PulseIqEvalLogic.Abandon(run, DateTime.UtcNow);
        try
        {
            await _graph.UpsertVertexAsync(RunCollection, run.Key!, run);
            foreach (var r in left) await _feedback.SetStatusAsync(r.QuestionKey, r.Status, r.Reason, null, null);
        }
        catch (Exception ex) { _logger.LogWarning(ex, "Eval run {Key} could not be closed.", run.Key); }
    }

    private static bool TryLock(long productId)
    {
        var now = DateTime.UtcNow;
        if (Running.TryGetValue(productId, out var since) && now - since > StaleRun) Running.TryRemove(productId, out _);
        return Running.TryAdd(productId, now);
    }

    private async Task ExecuteRunAsync(EvalRunDoc run, List<BenchmarkItemDoc> items, ClaimsPrincipal user)
    {
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            EvalResultDoc result;
            try { result = await EvaluateOneAsync(item, run.CompanyId, run.ProductId, user); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Eval question {Key} failed to run.", item.Key);
                result = new EvalResultDoc { QuestionKey = item.Key ?? "", Question = item.Question, Expectation = PulseIqEvalLogic.TypeOf(item), Status = "error", Reason = "The question could not be checked." };
            }
            run.Results[i] = result;
            PulseIqEvalLogic.Tally(run);
            await _graph.UpsertVertexAsync(RunCollection, run.Key!, run);
            await _feedback.SetStatusAsync(item.Key!, result.Status, result.Reason, null, null, result.Actual, result.GeneratedSql);
        }
        run.Status = "done";
        run.FinishedAt = DateTime.UtcNow;
        PulseIqEvalLogic.Tally(run);
        await _graph.UpsertVertexAsync(RunCollection, run.Key!, run);
        foreach (var key in PulseIqEvalLogic.RunsToPrune(await ListRunsAllAsync(run.CompanyId, run.ProductId)))
            await _graph.DeleteDocumentAsync(RunCollection, key);
    }

    private async Task<List<EvalRunDoc>> ListRunsAllAsync(long companyId, long productId) =>
        await _graph.QueryAsync<EvalRunDoc>(
            "FOR r IN @@c FILTER r.companyId == @company AND r.productId == @product SORT r.startedAt DESC RETURN { _key: r._key, startedAt: r.startedAt }",
            new Dictionary<string, object> { { "@c", RunCollection }, { "company", companyId }, { "product", productId } });

    private async Task<EvalResultDoc> EvaluateOneAsync(BenchmarkItemDoc item, long companyId, long productId, ClaimsPrincipal user)
    {
        using var scope = _scopes.CreateScope();
        // the services read the user from the HTTP context: give this background scope the person the run is for
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = new DefaultHttpContext { User = user, RequestServices = scope.ServiceProvider };
        var sessions = scope.ServiceProvider.GetRequiredService<ISessionManager>();
        var orchestrator = scope.ServiceProvider.GetRequiredService<AgentOrchestrator>();
        var sql = scope.ServiceProvider.GetRequiredService<SqlExecutionTool>();
        var userId = long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : 0;
        OrchestrationContext? context = null;

        async Task<EvalAgentAnswer> Ask()
        {
            var request = new UserMessageRequest
            {
                SessionId = "eval-" + Guid.NewGuid().ToString("N")[..10], Message = item.Question, ProductId = productId, UserId = userId, TenantId = companyId,
            };
            context = await sessions.GetActiveContextForRequestAsync(request, request.SessionId);
            context.Message = item.Question;
            context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = item.Question });
            context.ResolvedConceptLabels = new List<string>();
            context.AnswerBasis = null;
            context.SkipPersist = true;
            var result = await orchestrator.ProcessAsync(context);
            var f = context.AnswerBasis?.Figures;
            var generated = context.SqlState?.LastExecutedSql ?? context.SqlState?.GeneratedSql;
            return new EvalAgentAnswer
            {
                Success = result.Success,
                Error = result.Success ? null : "no answer",
                GeneratedSql = generated,
                Result = result.Success ? await RowsOf(context, generated) : null,
                Figures = f == null ? null : new AnswerFiguresDto
                {
                    Measure = f.Measure, Format = f.Format, Rows = f.Rows, Total = f.Total, Average = f.Average,
                    Min = f.Min, Max = f.Max, MinLabel = f.MinLabel, MaxLabel = f.MaxLabel, Top5Share = f.Top5Share,
                },
            };
        }

        // what the answer's SQL returns, read again under the same read-only rules as the ground truth
        async Task<ValuePulse.Backend.Models.API.Explorer.QueryModel?> RowsOf(OrchestrationContext c, string? generated)
        {
            if (c.Connection == null || PulseIqEvalLogic.ValidateGroundTruthSql(generated) != null) return null;
            try { return await sql.RunReadOnlyAsync(c.Connection, generated!); }
            catch (Exception ex)
            {
                _logger.LogInformation(ex, "The answer's SQL could not be read again for eval question {Key}.", item.Key);
                return null;
            }
        }

        // the ground truth runs on the same connection the agent used, through the SQL engine
        async Task<ValuePulse.Backend.Models.API.Explorer.QueryModel> Truth(string groundTruth)
        {
            if (context == null)
            {
                var request = new UserMessageRequest { SessionId = "eval-" + Guid.NewGuid().ToString("N")[..10], Message = item.Question, ProductId = productId, UserId = userId, TenantId = companyId };
                context = await sessions.GetActiveContextForRequestAsync(request, request.SessionId);
            }
            if (context.Connection == null) return new ValuePulse.Backend.Models.API.Explorer.QueryModel { Success = false, ErrorMessage = "the product has no data connection" };
            return await sql.RunReadOnlyAsync(context.Connection, groundTruth);
        }

        var res = await PulseIqEvalLogic.EvaluateAsync(item, Ask, Truth);
        return res;
    }

    // ---------------------------------------------------------------- schedule

    public async Task<EvalScheduleDoc?> GetScheduleAsync(long companyId, long productId)
    {
        await _graph.EnsureDocumentCollectionAsync(ScheduleCollection);
        var list = await _graph.QueryAsync<EvalScheduleDoc>(
            "FOR s IN @@c FILTER s.companyId == @company AND s.productId == @product RETURN s",
            new Dictionary<string, object> { { "@c", ScheduleCollection }, { "company", companyId }, { "product", productId } });
        return list.FirstOrDefault(s => PulseIqEvalLogic.Belongs(s.CompanyId, s.ProductId, companyId, productId));
    }

    public async Task<EvalScheduleDoc> SetScheduleAsync(long companyId, long productId, string frequency, ClaimsPrincipal user)
    {
        if (frequency is not ("off" or "daily" or "weekly")) throw new EvalRequestException("The schedule is off, daily or weekly.");
        var userId = long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var uid) ? uid : 0;
        var s = new EvalScheduleDoc
        {
            Key = $"{companyId}-{productId}", CompanyId = companyId, ProductId = productId, Frequency = frequency, UserId = userId,
            NextRunAt = PulseIqEvalLogic.NextRun(frequency, DateTime.UtcNow), PausedReason = "",
        };
        await _graph.EnsureDocumentCollectionAsync(ScheduleCollection);
        await _graph.UpsertVertexAsync(ScheduleCollection, s.Key, s);
        return s;
    }

    /// <summary>Runs every schedule that is due, as the person who set it; pauses (and says why) when they can no longer update the product.</summary>
    public async Task RunDueSchedulesAsync(DateTime now)
    {
        await _graph.EnsureDocumentCollectionAsync(ScheduleCollection);
        var due = await _graph.QueryAsync<EvalScheduleDoc>(
            "FOR s IN @@c FILTER s.frequency IN ['daily','weekly'] RETURN s",
            new Dictionary<string, object> { { "@c", ScheduleCollection } });
        foreach (var s in due)
        {
            if (PulseIqEvalLogic.Decide(s, true, now) == PulseIqEvalLogic.ScheduleAction.Skip) continue; // not due yet
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == s.UserId);
                var role = user == null ? null : await db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == user.RoleId);
                var extras = user == null ? null : await UserPermissionExtrasService.LiveScopesAsync(scope.ServiceProvider, user.Id);
                var principal = PulseIqEvalLogic.SchedulePrincipal(user, role, s.CompanyId, extras);
                var can = false;
                if (principal != null)
                {
                    // the access check reads who is asking from the HTTP context
                    scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext =
                        new DefaultHttpContext { User = principal, RequestServices = scope.ServiceProvider };
                    can = await scope.ServiceProvider.GetRequiredService<IResourceAccessEvaluator>()
                        .HasProductPermissionAsync(s.ProductId, "productUpdate", principal);
                }
                var action = PulseIqEvalLogic.Decide(s, can, now);
                if (action == PulseIqEvalLogic.ScheduleAction.Pause)
                {
                    s.PausedReason = "Paused: the person who set this schedule can no longer update this data product. Set the schedule again to resume.";
                    s.NextRunAt = PulseIqEvalLogic.NextRun(s.Frequency, now);
                    await _graph.UpsertVertexAsync(ScheduleCollection, s.Key!, s);
                }
                else if (action == PulseIqEvalLogic.ScheduleAction.Run)
                {
                    s.PausedReason = "";
                    s.LastRunAt = now;
                    s.NextRunAt = PulseIqEvalLogic.NextRun(s.Frequency, now);
                    await _graph.UpsertVertexAsync(ScheduleCollection, s.Key!, s);
                    try { await StartRunAsync(s.CompanyId, s.ProductId, principal!, "scheduled"); }
                    catch (EvalRequestException ex) { _logger.LogInformation("Scheduled eval run for product {Product} skipped: {Why}", s.ProductId, ex.Message); }
                }
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Scheduled eval for product {Product} failed.", s.ProductId); }
        }
    }
}

/// <summary>Wakes every few minutes and runs the evals that are due.</summary>
public sealed class PulseIqEvalScheduler : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PulseIqEvalScheduler> _logger;
    public PulseIqEvalScheduler(IServiceScopeFactory scopes, ILogger<PulseIqEvalScheduler> logger) { _scopes = scopes; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<PulseIqEvalService>()
                    .RunDueSchedulesAsync(DateTime.UtcNow);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { _logger.LogWarning(ex, "Eval scheduler pass failed."); }
            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }
}
