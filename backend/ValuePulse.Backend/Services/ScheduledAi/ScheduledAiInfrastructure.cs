using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Session;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.Auth;
using ValuePulse.Backend.API.Services.Collab;
using ValuePulse.Backend.API.Services.ResourceGrants;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.API.Threads;
using ValuePulse.Backend.Repository;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Services.ScheduledAi;

/// <summary>Tasks and runs in two Arango document collections (no database migration).</summary>
public sealed class ArangoScheduledAiStore : IScheduledAiStore
{
    public const string TaskCollection = "ScheduledAiTask";
    public const string RunCollection = "ScheduledAiRun";
    private static bool _ready;
    private readonly ArangoGraphService _arango;

    public ArangoScheduledAiStore(ArangoGraphService arango) { _arango = arango; }

    private async Task EnsureAsync()
    {
        if (_ready) return;
        await _arango.EnsureDocumentCollectionAsync(TaskCollection);
        await _arango.EnsureDocumentCollectionAsync(RunCollection);
        _ready = true;
    }

    public async Task<ScheduledAiTaskDoc?> GetAsync(string key)
    {
        await EnsureAsync();
        return (await _arango.QueryAsync<ScheduledAiTaskDoc>("FOR d IN @@c FILTER d._key == @k RETURN d",
            new Dictionary<string, object> { { "@c", TaskCollection }, { "k", key } })).FirstOrDefault();
    }

    public async Task<List<ScheduledAiTaskDoc>> ListAsync(long companyId, long userId)
    {
        await EnsureAsync();
        return await _arango.QueryAsync<ScheduledAiTaskDoc>("FOR d IN @@c FILTER d.companyId == @co AND d.createdById == @u SORT d.createdAt DESC RETURN d",
            new Dictionary<string, object> { { "@c", TaskCollection }, { "co", companyId }, { "u", userId } });
    }

    public async Task SaveAsync(ScheduledAiTaskDoc task)
    {
        await EnsureAsync();
        await _arango.UpsertVertexAsync(TaskCollection, task.Key, task);
    }

    public async Task DeleteAsync(string key)
    {
        await EnsureAsync();
        await _arango.QueryAsync<object>("FOR r IN @@r FILTER r.taskKey == @k REMOVE r IN @@r",
            new Dictionary<string, object> { { "@r", RunCollection }, { "k", key } });
        await _arango.DeleteDocumentAsync(TaskCollection, key);
    }

    public async Task AddRunAsync(ScheduledAiRunDoc run)
    {
        await EnsureAsync();
        await _arango.UpsertVertexAsync(RunCollection, run.Key, run);
    }

    public async Task<List<ScheduledAiRunDoc>> RunsAsync(string taskKey, int limit)
    {
        await EnsureAsync();
        return await _arango.QueryAsync<ScheduledAiRunDoc>("FOR r IN @@c FILTER r.taskKey == @k SORT r.at DESC LIMIT @n RETURN r",
            new Dictionary<string, object> { { "@c", RunCollection }, { "k", taskKey }, { "n", limit } });
    }
}

/// <summary>The task's recurring job: the shared schedule rules and Hangfire registration, one job per task.</summary>
public sealed class HangfireScheduledAiJobs : IScheduledAiJobs
{
    private readonly IRecurringJobManager _manager;
    public HangfireScheduledAiJobs(IRecurringJobManager manager) { _manager = manager; }
    public static string JobId(string key) => $"ai-task-{key}";

    public void Apply(ScheduledAiTaskDoc t) =>
        RecurringSchedules.ApplyAll(_manager, JobId(t.Key), new[] { ScheduledAiRules.ScheduleOf(t) }, (jobId, cron, zone) =>
            _manager.AddOrUpdate<ScheduledAiTaskRunner>(jobId, r => r.RunScheduledAsync(t.Key), cron, new RecurringJobOptions { TimeZone = zone }));

    public void Remove(string key) => RecurringSchedules.RemoveAll(_manager, JobId(key));
}

/// <summary>Asks the question through the full PulseIQ agent as the task's creator (their role, their access to the product).</summary>
public class OrchestratorScheduledAiAnswerer : IScheduledAiAnswerer
{
    private readonly IServiceScopeFactory _scopes;
    private readonly AppDbContext _db;
    private readonly ILogger<OrchestratorScheduledAiAnswerer> _log;
    public OrchestratorScheduledAiAnswerer(IServiceScopeFactory scopes, AppDbContext db, ILogger<OrchestratorScheduledAiAnswerer> log)
    { _scopes = scopes; _db = db; _log = log; }

    protected virtual async Task<ClaimsPrincipal?> PrincipalAsync(long userId, long companyId, CancellationToken ct)
    {
        // the creator's own role and permissions, exactly as when they sign in (never a service identity with wider reach)
        var u = await _db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == userId && x.CompanyId == companyId && x.Status == "active", ct);
        if (u == null) return null;
        var role = await _db.Roles.AsNoTracking().FirstOrDefaultAsync(r => r.Id == u.RoleId && r.CompanyId == u.CompanyId, ct);
        using var own = _scopes.CreateScope();
        var extras = await UserPermissionExtrasService.LiveScopesAsync(own.ServiceProvider, u.Id);
        return ApplicationSessionPrincipalFactory.Create(u, role, extras);
    }

    /// <summary>Makes the creator the ambient user for this scope. Must be called from the method that then awaits the work:
    /// the accessor is AsyncLocal, so a value set inside an awaited helper would not reach its caller.</summary>
    private static void SignInAs(IServiceScope scope, ClaimsPrincipal principal) =>
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext { User = principal, RequestServices = scope.ServiceProvider };

    protected virtual async Task<bool> CanAsync(IServiceScope scope, ClaimsPrincipal principal, long productId, CancellationToken ct)
    {
        return await scope.ServiceProvider.GetRequiredService<IResourceAccessEvaluator>().HasProductPermissionAsync(productId, "productAIChat", principal, ct);
    }

    public async Task<bool> CanAskAsync(long productId, long userId, long companyId, CancellationToken ct)
    {
        var principal = await PrincipalAsync(userId, companyId, ct);
        if (principal == null) return false;
        using var scope = _scopes.CreateScope();
        SignInAs(scope, principal);
        try { return await CanAsync(scope, principal, productId, ct); }
        finally { scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = null; }
    }

    public async Task<string?> ProductNameAsync(long productId, CancellationToken ct) =>
        await _db.Products.AsNoTracking().Where(p => p.Id == productId).Select(p => p.Name).FirstOrDefaultAsync(ct);

    public async Task<ScheduledAiAnswer> AskAsync(ScheduledAiTaskDoc task, CancellationToken ct)
    {
        var principal = await PrincipalAsync(task.CreatedById, task.CompanyId, ct)
            ?? throw new ScheduledAiNoAccessException("The person who set this up no longer has an account.");
        using var scope = _scopes.CreateScope();
        // run the whole answer as the creator: their principal is the ambient user for the access checks and tools below
        SignInAs(scope, principal);
        try
        {
            if (!await CanAsync(scope, principal, task.ProductId, ct))
                throw new ScheduledAiNoAccessException($"The person who set this up can no longer use PulseIQ on {task.ProductName ?? "this data product"}.");
            return await AskAsCreatorAsync(scope, task, ct);
        }
        finally { scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = null; }
    }

    protected virtual async Task<ScheduledAiAnswer> AskAsCreatorAsync(IServiceScope scope, ScheduledAiTaskDoc task, CancellationToken ct)
    {
        var sessions = scope.ServiceProvider.GetRequiredService<ISessionManager>();
        var orchestrator = scope.ServiceProvider.GetRequiredService<AgentOrchestrator>();
        var request = new UserMessageRequest
        {
            SessionId = "scheduled-" + Guid.NewGuid().ToString("N")[..10], Message = task.Question,
            ProductId = task.ProductId, UserId = task.CreatedById, TenantId = task.CompanyId,
        };
        var context = await sessions.GetActiveContextForRequestAsync(request, request.SessionId);
        context.Message = task.Question;
        context.ConversationHistory.Add(new ChatMessage { Role = "user", Content = task.Question });
        context.ResolvedConceptLabels = new List<string>();
        context.AnswerBasis = null;
        context.SkipPersist = true;

        var result = await orchestrator.ProcessAsync(context);
        if (!result.Success || result.Output is not Conversation conversation)
            throw new ScheduledAiException(502, "PulseIQ could not answer the question.");
        var chunks = JsonSerializer.SerializeToElement(conversation.Chunks, typeof(List<FormatCompoundBaseDto>));
        var answer = ScheduledAiRules.Extract(chunks);
        if (string.IsNullOrWhiteSpace(answer.Text) && answer.Rows == null) throw new ScheduledAiException(502, "PulseIQ returned no answer.");
        var f = context.AnswerBasis?.Figures;
        answer.Value = ScheduledAiRules.Headline(answer.Rows, f?.Total, f?.Average, answer.Columns);
        return answer;
    }
}

/// <summary>Delivery with the existing CollabIQ services: channel posts, direct messages and in-platform mail.</summary>
public class CollabScheduledAiDelivery : IScheduledAiDelivery
{
    private readonly CollabChatService _chat;
    private readonly CollabMailService _mail;
    private readonly AppDbContext _db;
    private readonly IConfiguration _cfg;
    public CollabScheduledAiDelivery(CollabChatService chat, CollabMailService mail, AppDbContext db, IConfiguration cfg)
    { _chat = chat; _mail = mail; _db = db; _cfg = cfg; }

    private string TaskUrl(ScheduledAiTaskDoc t) => ScheduledAiRules.TaskUrl(_cfg?["Collab:AppUrl"], t.Key);

    public async Task ValidateAsync(ScheduledAiTaskDoc t, CancellationToken ct)
    {
        if (t.DestKind == "channel")
        {
            if (!Guid.TryParse(t.ChannelId, out var id)) throw new ScheduledAiException(400, "Choose a channel to send the answer to.");
            var channels = await _chat.ChannelsAsync(t.CompanyId, t.CreatedById, ct);
            var found = channels.Select(c => JsonSerializer.SerializeToElement(c)).FirstOrDefault(c => c.GetProperty("id").GetGuid() == id && c.GetProperty("kind").GetString() == "channel");
            if (found.ValueKind == JsonValueKind.Undefined) throw new ScheduledAiException(400, "You can't post in that channel.");
            t.DestName = "#" + found.GetProperty("name").GetString();
            return;
        }
        if (t.PersonId is not long pid) throw new ScheduledAiException(400, "Choose the person to send the answer to.");
        var name = await _db.Users.AsNoTracking().Where(u => u.Id == pid && u.CompanyId == t.CompanyId && u.Kind != "service" && u.Kind != "support" && u.Status != "inactive")
            .Select(u => u.Name ?? u.Email).FirstOrDefaultAsync(ct) ?? throw new ScheduledAiException(400, "Choose a person from your organization.");
        t.DestName = $"{name} ({(t.DestKind == "dm" ? "direct message" : "mail")})";
    }

    /// <summary>
    /// The person a direct message or mail goes to. A channel names nobody: what may be posted there follows the
    /// creator's access and their right to post in it (checked here), not each member's PulseIQ permission.
    /// </summary>
    public async Task<List<long>> AudienceAsync(ScheduledAiTaskDoc t, CancellationToken ct)
    {
        if (t.DestKind != "channel") return t.PersonId is long p ? new() { p } : new();
        if (!Guid.TryParse(t.ChannelId, out var id)) throw new CollabDeliveryException("The destination no longer exists.");
        // the creator must still be able to post there (a private channel they left, a deleted one)
        if (!await CreatorCanPostAsync(t, id, ct))
            throw new CollabDeliveryException("The person who set this up can no longer post in that channel.");
        return new();
    }

    protected virtual async Task<bool> CreatorCanPostAsync(ScheduledAiTaskDoc t, Guid channelId, CancellationToken ct) =>
        (await _chat.ChannelsAsync(t.CompanyId, t.CreatedById, ct)).Select(c => JsonSerializer.SerializeToElement(c)).Any(c => c.GetProperty("id").GetGuid() == channelId);

    public async Task<string> DeliverAsync(ScheduledAiTaskDoc t, ScheduledAiAnswer a, DateTime at, double? value, bool condition, CancellationToken ct)
    {
        try
        {
            switch (t.DestKind)
            {
                case "channel":
                    await _chat.PostSystemAsync(t.CompanyId, Guid.Parse(t.ChannelId!), ScheduledAiRules.Message(t, a, at, TaskUrl(t), value, condition), new(), ct);
                    return $"Posted to {t.DestName}";
                case "dm":
                {
                    var dm = JsonSerializer.SerializeToElement(await _chat.DirectAsync(t.CompanyId, t.CreatedById, new() { t.PersonId!.Value }, ct));
                    await _chat.PostSystemAsync(t.CompanyId, dm.GetProperty("id").GetGuid(), ScheduledAiRules.Message(t, a, at, TaskUrl(t), value, condition), new(), ct);
                    return $"Sent to {t.DestName}";
                }
                default:
                {
                    // an existing mailbox only: a background run never creates one for anybody
                    var to = await MailAddressAsync(t.CompanyId, t.PersonId!.Value, ct) ?? throw new CollabDeliveryException("Not sent: the person has no CollabIQ mailbox.");
                    if (await MailAddressAsync(t.CompanyId, t.CreatedById, ct) == null) throw new CollabDeliveryException("Not sent: the person who set this up has no CollabIQ mailbox. Open Mail once to set it up.");
                    await _mail.SendAsync(t.CompanyId, t.CreatedById, new CollabSendInput { To = new() { to }, Subject = $"{t.Name} · scheduled PulseIQ answer", Html = ScheduledAiRules.Html(t, a, at, TaskUrl(t)) }, ct);
                    return $"Mailed to {t.DestName}";
                }
            }
        }
        catch (CollabException ex) { throw new CollabDeliveryException(ex.Message); }
        catch (InvalidOperationException) { throw new CollabDeliveryException("The destination no longer exists."); }
    }

    /// <summary>The person's existing mailbox address, or null when they have none.</summary>
    protected virtual Task<string?> MailAddressAsync(long companyId, long userId, CancellationToken ct) => _mail.AddressAsync(companyId, userId, ct);
}
