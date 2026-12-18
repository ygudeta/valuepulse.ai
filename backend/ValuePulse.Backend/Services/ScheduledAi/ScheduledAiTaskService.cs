using System.Globalization;
using ValuePulse.Backend.API.Service;
using ValuePulse.Backend.API.Services.BoardDelivery;

namespace ValuePulse.Backend.API.Services.ScheduledAi;

/// <summary>Where tasks and their runs are kept (the Arango document store, like dashboard deliveries).</summary>
public interface IScheduledAiStore
{
    Task<ScheduledAiTaskDoc?> GetAsync(string key);
    Task<List<ScheduledAiTaskDoc>> ListAsync(long companyId, long userId);
    Task SaveAsync(ScheduledAiTaskDoc task);
    /// <summary>Removes the task and its run history.</summary>
    Task DeleteAsync(string key);
    Task AddRunAsync(ScheduledAiRunDoc run);
    Task<List<ScheduledAiRunDoc>> RunsAsync(string taskKey, int limit);
}

/// <summary>Asks the question again through the normal PulseIQ path, as the task's creator.</summary>
public interface IScheduledAiAnswerer
{
    /// <exception cref="ScheduledAiNoAccessException">The creator no longer has access to the data.</exception>
    Task<ScheduledAiAnswer> AskAsync(ScheduledAiTaskDoc task, CancellationToken ct);
    Task<bool> CanAskAsync(long productId, long userId, long companyId, CancellationToken ct);
    Task<string?> ProductNameAsync(long productId, CancellationToken ct);
}

/// <summary>Posts the answer in CollabIQ (a channel, a direct message) or in-platform mail.</summary>
public interface IScheduledAiDelivery
{
    /// <summary>Checks the destination and fills its display name; throws <see cref="ScheduledAiException"/> (400) when it can't be used.</summary>
    Task ValidateAsync(ScheduledAiTaskDoc task, CancellationToken ct);
    /// <returns>What happened, e.g. "Posted to #airline-360". Throws when it could not be sent.</returns>
    /// <summary>The other people who would read the message (channel members, or the one person). Throws <see cref="CollabDeliveryException"/> when the creator can no longer post there.</summary>
    Task<List<long>> AudienceAsync(ScheduledAiTaskDoc task, CancellationToken ct);
    Task<string> DeliverAsync(ScheduledAiTaskDoc task, ScheduledAiAnswer answer, DateTime at, double? value, bool condition, CancellationToken ct);
}

/// <summary>The recurring job of a task, in the shared Hangfire machinery.</summary>
public interface IScheduledAiJobs
{
    void Apply(ScheduledAiTaskDoc task);
    void Remove(string key);
}

/// <summary>Create, edit, pause, resume, delete and list a person's own tasks; any other person's is "not found".</summary>
public sealed class ScheduledAiTaskService
{
    private readonly IScheduledAiStore _store;
    private readonly IScheduledAiAnswerer _answerer;
    private readonly IScheduledAiDelivery _delivery;
    private readonly IScheduledAiJobs _jobs;
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    public ScheduledAiTaskService(IScheduledAiStore store, IScheduledAiAnswerer answerer, IScheduledAiDelivery delivery, IScheduledAiJobs jobs)
    { _store = store; _answerer = answerer; _delivery = delivery; _jobs = jobs; }

    public Task<List<ScheduledAiTaskDoc>> ListAsync(long companyId, long userId) => _store.ListAsync(companyId, userId);

    public async Task<ScheduledAiTaskDoc> GetAsync(long companyId, long userId, string key)
    {
        var t = await _store.GetAsync(key);
        // someone else's task (same or another organization) is indistinguishable from a missing one
        if (t == null || t.CompanyId != companyId || t.CreatedById != userId) throw new ScheduledAiException(404, "Scheduled task not found.");
        return t;
    }

    public async Task<ScheduledAiTaskDoc> SaveAsync(long companyId, long userId, string? key, ScheduledAiTaskInput input, CancellationToken ct)
    {
        // an edit waits for a run that is posting, so the run's record can't overwrite the edit (and the edit applies next run)
        await using var held = key == null ? null : await ScheduledAiTaskLocks.EnterAsync(key, ct);
        ScheduledAiTaskDoc t;
        if (key == null)
        {
            if ((await _store.ListAsync(companyId, userId)).Count >= ScheduledAiRules.MaxTasksPerPerson)
                throw new ScheduledAiException(400, $"You can have {ScheduledAiRules.MaxTasksPerPerson} scheduled tasks at most. Delete one you no longer need.");
            t = new ScheduledAiTaskDoc { Key = Guid.NewGuid().ToString("N")[..16], CompanyId = companyId, CreatedById = userId, CreatedAt = Clock() };
        }
        else t = await GetAsync(companyId, userId, key);

        var question = (input.Question ?? "").Trim();
        if (question.Length == 0) throw new ScheduledAiException(400, "Write the question to ask.");
        if (question.Length > ScheduledAiRules.MaxQuestion) throw new ScheduledAiException(400, $"The question is limited to {ScheduledAiRules.MaxQuestion} characters.");
        var productId = key == null ? input.ProductId : t.ProductId; // a task keeps the data product it was created on
        if (productId <= 0) throw new ScheduledAiException(400, "Choose the data product to ask.");
        if (!await _answerer.CanAskAsync(productId, userId, companyId, ct)) throw new ScheduledAiException(400, "You can't use PulseIQ on this data product.");

        t.Question = question;
        t.ProductId = productId;
        t.ProductName = await _answerer.ProductNameAsync(productId, ct) ?? t.ProductName;
        var name = (input.Name ?? "").Trim();
        t.Name = name.Length > 0 ? (name.Length > 80 ? name[..80] : name) : (question.Length > 60 ? question[..60].TrimEnd() + "…" : question);

        t.Kind = input.Kind == "condition" ? "condition" : input.Kind is null or "schedule" ? "schedule"
            : throw new ScheduledAiException(400, "Choose when to run: on a schedule, or when a condition is met.");
        t.Hour = input.Hour ?? 8; t.Minute = input.Minute ?? 0;
        if (t.Hour is < 0 or > 23 || t.Minute is < 0 or > 59) throw new ScheduledAiException(400, "Choose a time of day.");
        if (!ScheduleRules.TryResolveTimeZone(input.TimeZone, out _)) throw new ScheduledAiException(400, "That time zone isn't known.");
        t.TimeZone = string.IsNullOrWhiteSpace(input.TimeZone) ? "UTC" : input.TimeZone!;
        if (t.Kind == "schedule")
        {
            t.Frequency = input.Frequency ?? "";
            if (!ScheduledAiRules.Frequencies.Contains(t.Frequency)) throw new ScheduledAiException(400, "Choose how often: daily, weekly or monthly.");
            t.Weekday = input.Weekday ?? 1; t.Day = input.Day ?? 1;
            if (t.Weekday is < 0 or > 6) throw new ScheduledAiException(400, "Choose a weekday.");
            if (t.Day is < 1 or > 28) throw new ScheduledAiException(400, "Choose a day of the month from 1 to 28.");
            t.ConditionOp = null; t.ConditionValue = null; t.ConditionMet = false;
        }
        else
        {
            var op = (input.ConditionOp ?? "").Trim();
            if (!ScheduledAiRules.Ops.Contains(op)) throw new ScheduledAiException(400, "Choose a comparison: >, >=, <, <= or =.");
            var number = ScheduledAiRules.ConditionNumber(input.ConditionValue);
            if (number == null)
                throw new ScheduledAiException(400, "Enter the number to compare the answer with, for example 2. It must be a plain number between -1,000,000,000,000,000 and 1,000,000,000,000,000.");
            if (input.CheckEvery is not ("hourly" or "daily")) throw new ScheduledAiException(400, "Choose how often to check: every hour or every day.");
            if (t.ConditionOp != op || t.ConditionValue != number) t.ConditionMet = false; // a new condition starts fresh
            t.ConditionOp = op; t.ConditionValue = number; t.CheckEvery = input.CheckEvery;
        }
        t.DestKind = input.DestKind ?? "";
        if (t.DestKind is not ("channel" or "dm" or "email")) throw new ScheduledAiException(400, "Choose where to send the answer: a channel, a direct message or an email.");
        t.ChannelId = t.DestKind == "channel" ? input.ChannelId : null;
        t.PersonId = t.DestKind == "channel" ? null : input.PersonId;
        await _delivery.ValidateAsync(t, ct);

        t.Cron = ScheduledAiRules.BuildCron(t);
        t.UpdatedAt = Clock();
        t.NextAt = ScheduledAiRules.NextRun(t, t.UpdatedAt);
        t.PausedReason = t.Paused ? t.PausedReason : null;
        await _store.SaveAsync(t);
        _jobs.Apply(t);
        return t;
    }

    public async Task<ScheduledAiTaskDoc> SetPausedAsync(long companyId, long userId, string key, bool paused)
    {
        // waits for a run that is posting: the pause then lands after it, and every later run sees it before posting
        await using var held = await ScheduledAiTaskLocks.EnterAsync(key);
        var t = await GetAsync(companyId, userId, key);
        t.Paused = paused;
        t.PausedReason = paused ? "Paused by you." : null;
        if (!paused && t.LastStatus == "no-access") { t.LastStatus = null; t.LastError = null; }
        t.UpdatedAt = Clock();
        t.NextAt = ScheduledAiRules.NextRun(t, t.UpdatedAt);
        await _store.SaveAsync(t);
        _jobs.Apply(t);
        return t;
    }

    /// <summary>Removes the task, its recurring job and its history; messages already sent stay in CollabIQ.</summary>
    public async Task DeleteAsync(long companyId, long userId, string key)
    {
        // waits for a run that is posting; once removed, a run still asking finds no task and posts nothing
        await using var held = await ScheduledAiTaskLocks.EnterAsync(key);
        var t = await GetAsync(companyId, userId, key);
        _jobs.Remove(t.Key);
        await _store.DeleteAsync(t.Key);
    }

    public async Task<List<ScheduledAiRunDoc>> RunsAsync(long companyId, long userId, string key, int limit = 50)
    {
        var t = await GetAsync(companyId, userId, key);
        return await _store.RunsAsync(t.Key, limit);
    }
}

/// <summary>Runs a task: asks, stores the run, and delivers when the schedule or condition says so.</summary>
public sealed class ScheduledAiTaskRunner
{
    private readonly IScheduledAiStore _store;
    private readonly IScheduledAiAnswerer _answerer;
    private readonly IScheduledAiDelivery _delivery;
    private readonly IScheduledAiJobs _jobs;
    private readonly ILogger<ScheduledAiTaskRunner> _log;
    public Func<DateTime> Clock { get; set; } = () => DateTime.UtcNow;

    public ScheduledAiTaskRunner(IScheduledAiStore store, IScheduledAiAnswerer answerer, IScheduledAiDelivery delivery, IScheduledAiJobs jobs, ILogger<ScheduledAiTaskRunner> log)
    { _store = store; _answerer = answerer; _delivery = delivery; _jobs = jobs; _log = log; }

    /// <summary>The Hangfire job of one task. A deleted or paused task does nothing.</summary>
    public async Task RunScheduledAsync(string key)
    {
        var t = await _store.GetAsync(key);
        if (t == null || t.Paused) return;
        await RunAsync(t, t.Kind == "condition" ? "condition" : "schedule", CancellationToken.None);
    }

    /// <summary>Run now (the person's own task only); works for a paused task and leaves it paused.</summary>
    public async Task<ScheduledAiRunDoc> RunNowAsync(long companyId, long userId, string key, CancellationToken ct)
    {
        var t = await _store.GetAsync(key);
        if (t == null || t.CompanyId != companyId || t.CreatedById != userId) throw new ScheduledAiException(404, "Scheduled task not found.");
        return await RunAsync(t, "run-now", ct);
    }

    public async Task<ScheduledAiRunDoc> RunAsync(ScheduledAiTaskDoc t, string trigger, CancellationToken ct)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var at = Clock();
        var run = new ScheduledAiRunDoc { Key = Guid.NewGuid().ToString("N")[..16], TaskKey = t.Key, CompanyId = t.CompanyId, At = at, Trigger = trigger, Status = "pending" };
        ScheduledAiAnswer? answer = null;
        bool? newConditionMet = null;
        try
        {
            answer = await _answerer.AskAsync(t, ct);
            run.Answer = answer.Text; run.Columns = answer.Columns; run.Rows = answer.Rows; run.Sql = answer.Sql;
        }
        catch (ScheduledAiNoAccessException ex)
        {
            // never send as someone who can no longer see the data: pause with the reason
            run.Status = "no-access"; run.Error = ex.Message;
            t.Paused = true; t.PausedReason = "Paused: no access. " + ex.Message;
            _jobs.Remove(t.Key);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Run now whose request went away: the run is still recorded (A7), with the reason
            run.Status = "failed"; run.Error = "The run was cancelled before PulseIQ answered.";
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Scheduled AI task {Key} could not ask its question", t.Key);
            run.Status = "failed";
            run.Error = ex is ScheduledAiException ? ex.Message : "PulseIQ could not answer the question this time.";
        }

        // From the re-read to the stored record, an edit, pause or delete of this task waits (ScheduledAiTaskLocks): it lands
        // either before the re-read, and this run sees it and posts nothing, or after the run is recorded. A second run of
        // the same task also waits, and then sees the condition state the first one left (no duplicate alert).
        await using var held = await ScheduledAiTaskLocks.EnterAsync(t.Key, CancellationToken.None);
        var fresh = await _store.GetAsync(t.Key);
        // deleted while this run was asking: post nothing and store nothing for it
        if (fresh == null) { _jobs.Remove(t.Key); return run; }
        var sameCondition = fresh.ConditionOp == t.ConditionOp && fresh.ConditionValue == t.ConditionValue;

        if (answer != null)
        {
            var send = true;
            if (t.Kind == "condition")
            {
                run.Value = answer.Value;
                if (answer.Value == null)
                {
                    run.Status = "failed"; run.Error = "The answer has no single number to check against the condition (it has none, or several to choose from). Ask for one measure, for example a rate."; send = false;
                }
                else
                {
                    run.Met = BoardDeliveryService.Compare(answer.Value.Value, t.ConditionOp ?? ">", t.ConditionValue ?? 0);
                    send = ScheduledAiRules.ShouldSend(run.Met.Value, sameCondition && fresh.ConditionMet, trigger);
                    // remembered only once the alert went out (or none was due), so a failed delivery is tried again next check
                    if (!send) newConditionMet = run.Met.Value;
                    if (!send) { run.Status = "checked"; run.Delivery = run.Met.Value ? "Condition still met; already sent." : "Condition not met."; }
                }
            }
            // a task paused while this run was asking must not post (run-now is the person's own explicit request)
            if (send && fresh.Paused && trigger != "run-now")
            {
                send = false;
                run.Status = "checked"; run.Delivery = "Paused before sending; nothing was sent.";
            }
            if (send)
            {
                try
                {
                    // the answer must not reach a named person who can't use PulseIQ on this data product
                    foreach (var person in (await _delivery.AudienceAsync(t, ct)).Where(p => p != t.CreatedById).Distinct())
                        if (!await _answerer.CanAskAsync(t.ProductId, person, t.CompanyId, ct))
                            throw new ScheduledAiException(403, $"Not sent: someone in {t.DestName} can't use PulseIQ on {t.ProductName ?? "this data product"}. Choose a destination only people with access can read.");
                    run.Delivery = await _delivery.DeliverAsync(t, answer, at, run.Value, t.Kind == "condition", ct);
                    run.Delivered = true; run.Status = "delivered";
                    if (run.Met != null) newConditionMet = run.Met.Value;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    run.Status = "delivery-failed";
                    run.Error = run.Delivery = "Delivery was cancelled before it finished.";
                }
                catch (Exception ex)
                {
                    // the answer stays stored; the reason is on the run
                    run.Status = "delivery-failed";
                    run.Error = run.Delivery = ex is ScheduledAiException or CollabDeliveryException ? ex.Message : "The answer could not be delivered.";
                    _log.LogWarning(ex, "Scheduled AI task {Key} could not deliver", t.Key);
                }
            }
        }

        run.DurationMs = clock.ElapsedMilliseconds;
        // carry only this run's outcome onto the current copy, so edits made meanwhile are kept
        if (t.Paused && !fresh.Paused) { fresh.Paused = true; fresh.PausedReason = t.PausedReason; }
        if (newConditionMet != null && sameCondition) fresh.ConditionMet = newConditionMet.Value;
        fresh.LastRunAt = at; fresh.LastStatus = run.Status; fresh.LastError = run.Status is "failed" or "delivery-failed" or "no-access" ? run.Error : null;
        // the next time moves forward after every run, also after a failure (no retry storm; the next scheduled run still happens)
        fresh.NextAt = ScheduledAiRules.NextRun(fresh, at);
        await _store.AddRunAsync(run);
        await _store.SaveAsync(fresh);
        return run;
    }
}

/// <summary>
/// One lock per task. A run holds it from its last read of the task to its stored record (the posting in between), and
/// edit, pause and delete take it too, so a pause or delete is never overtaken by a post that started after it.
/// In-process: the backend runs one instance, with its Hangfire server inside it.
/// </summary>
public static class ScheduledAiTaskLocks
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> Locks = new();

    public static async Task<IAsyncDisposable> EnterAsync(string key, CancellationToken ct = default)
    {
        var gate = Locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        return new Held(gate);
    }

    private sealed class Held(SemaphoreSlim gate) : IAsyncDisposable
    {
        private int _done;
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) gate.Release();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>A destination that can't take the message (channel gone, person not found, no mailbox).</summary>
public sealed class CollabDeliveryException(string message) : Exception(message);
