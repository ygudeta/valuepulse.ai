using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ValuePulse.Backend.API.Services.ScheduledAi;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Scheduled PulseIQ tasks: validation, who can see what, the weekly run, conditions, no-access, failures, delete.</summary>
public class ScheduledAiTaskTests
{
    const long Co = 7, Me = 11, Other = 12;

    sealed class Store : IScheduledAiStore
    {
        public readonly Dictionary<string, ScheduledAiTaskDoc> Tasks = new();
        public readonly List<ScheduledAiRunDoc> Runs = new();
        public Task<ScheduledAiTaskDoc?> GetAsync(string key) => Task.FromResult(Tasks.GetValueOrDefault(key));
        public Task<List<ScheduledAiTaskDoc>> ListAsync(long c, long u) => Task.FromResult(Tasks.Values.Where(t => t.CompanyId == c && t.CreatedById == u).ToList());
        public Task SaveAsync(ScheduledAiTaskDoc t) { Tasks[t.Key] = t; return Task.CompletedTask; }
        public Task DeleteAsync(string key) { Tasks.Remove(key); Runs.RemoveAll(r => r.TaskKey == key); return Task.CompletedTask; }
        public Task AddRunAsync(ScheduledAiRunDoc r) { Runs.Add(r); return Task.CompletedTask; }
        public Task<List<ScheduledAiRunDoc>> RunsAsync(string k, int n) => Task.FromResult(Runs.Where(r => r.TaskKey == k).OrderByDescending(r => r.At).Take(n).ToList());
    }

    sealed class Answerer : IScheduledAiAnswerer
    {
        public Queue<Func<ScheduledAiAnswer>> Next = new();
        public int Asked;
        public bool Allowed = true;
        public Action? OnAsk;
        public readonly HashSet<long> Denied = new();
        public Task<bool> CanAskAsync(long p, long u, long c, CancellationToken ct) => Task.FromResult(Allowed && !Denied.Contains(u));
        public Task<string?> ProductNameAsync(long p, CancellationToken ct) => Task.FromResult<string?>("Airline 360");
        public Task<ScheduledAiAnswer> AskAsync(ScheduledAiTaskDoc t, CancellationToken ct)
        {
            Asked++;
            OnAsk?.Invoke();
            return Task.FromResult(Next.Dequeue()());
        }
    }

    sealed class Delivery : IScheduledAiDelivery
    {
        public readonly List<string> Sent = new();
        public bool Fail;
        public List<long> Audience = new();
        public bool CreatorLostChannel;
        public Action? OnDeliver;
        public Task<List<long>> AudienceAsync(ScheduledAiTaskDoc t, CancellationToken ct)
        {
            if (CreatorLostChannel) throw new CollabDeliveryException("The person who set this up can no longer post in that channel.");
            return Task.FromResult(Audience);
        }
        public Task ValidateAsync(ScheduledAiTaskDoc t, CancellationToken ct)
        {
            if (t.DestKind == "channel" && t.ChannelId == null) throw new ScheduledAiException(400, "Choose a channel to send the answer to.");
            t.DestName = t.DestKind == "channel" ? "#airline-360" : "Dana";
            return Task.CompletedTask;
        }
        public Task<string> DeliverAsync(ScheduledAiTaskDoc t, ScheduledAiAnswer a, DateTime at, double? value, bool condition, CancellationToken ct)
        {
            if (Fail) throw new CollabDeliveryException("The channel no longer exists.");
            OnDeliver?.Invoke();
            Sent.Add(a.Text);
            return Task.FromResult("Posted to " + t.DestName);
        }
    }

    sealed class Jobs : IScheduledAiJobs
    {
        public readonly Dictionary<string, string> Registered = new();
        public void Apply(ScheduledAiTaskDoc t) { if (t.Paused) Registered.Remove(t.Key); else Registered[t.Key] = t.Cron; }
        public void Remove(string key) => Registered.Remove(key);
    }

    sealed class World
    {
        public Store Store = new(); public Answerer Answerer = new(); public Delivery Delivery = new(); public Jobs Jobs = new();
        public DateTime Now = new(2026, 12, 7, 6, 0, 0, DateTimeKind.Utc); // a Monday
        public ScheduledAiTaskService Service;
        public ScheduledAiTaskRunner Runner;
        public World()
        {
            Service = new(Store, Answerer, Delivery, Jobs) { Clock = () => Now };
            Runner = new(Store, Answerer, Delivery, Jobs, NullLogger<ScheduledAiTaskRunner>.Instance) { Clock = () => Now };
        }
        public Task<ScheduledAiTaskDoc> Create(ScheduledAiTaskInput? input = null) => Service.SaveAsync(Co, Me, null, input ?? Weekly(), default);
    }

    static ScheduledAiTaskInput Weekly() => new()
    {
        Question = "What was the cancellation rate by route?", ProductId = 5, Kind = "schedule", Frequency = "weekly", Weekday = 1, Hour = 8, TimeZone = "UTC",
        DestKind = "channel", ChannelId = Guid.NewGuid().ToString(),
    };

    static ScheduledAiTaskInput Condition(double v = 2) => new()
    {
        Question = "Cancellation rate this week", ProductId = 5, Kind = "condition", ConditionOp = ">", ConditionValue = JsonDocument.Parse(v.ToString(System.Globalization.CultureInfo.InvariantCulture)).RootElement,
        CheckEvery = "daily", Hour = 6, TimeZone = "UTC", DestKind = "dm", PersonId = 3,
    };

    static ScheduledAiAnswer Ans(string text, double? value = null) => new() { Text = text, Sql = "SELECT 1", Value = value, Columns = new() { "route" }, Rows = new() { new() { "A-B" } } };

    // ------------------------------------------------------------ A4 validation

    [Theory]
    [InlineData("", 5, "weekly", "channel", "Write the question")]
    [InlineData("q", 0, "weekly", "channel", "Choose the data product")]
    [InlineData("q", 5, "yearly", "channel", "Choose how often")]
    [InlineData("q", 5, "weekly", "slack", "Choose where to send")]
    public async Task Missing_pieces_are_refused_in_plain_words_and_nothing_is_saved(string q, long product, string freq, string dest, string message)
    {
        var w = new World();
        var input = Weekly(); input.Question = q; input.ProductId = product; input.Frequency = freq; input.DestKind = dest;
        var ex = await Assert.ThrowsAsync<ScheduledAiException>(() => w.Create(input));
        ex.Status.Should().Be(400);
        ex.Message.Should().Contain(message);
        w.Store.Tasks.Should().BeEmpty();
        w.Jobs.Registered.Should().BeEmpty();
    }

    [Fact]
    public async Task A_condition_value_that_is_not_a_number_is_refused()
    {
        var w = new World();
        var input = Condition(); input.ConditionValue = JsonDocument.Parse("\"lots\"").RootElement;
        var ex = await Assert.ThrowsAsync<ScheduledAiException>(() => w.Create(input));
        ex.Status.Should().Be(400);
        ex.Message.Should().Contain("number");
        w.Store.Tasks.Should().BeEmpty();
    }

    [Fact]
    public async Task A_destination_the_person_cannot_use_is_refused()
    {
        var w = new World();
        var input = Weekly(); input.ChannelId = null;
        (await Assert.ThrowsAsync<ScheduledAiException>(() => w.Create(input))).Status.Should().Be(400);
    }

    [Fact]
    public async Task No_access_to_the_data_product_means_no_task()
    {
        var w = new World { };
        w.Answerer.Allowed = false;
        (await Assert.ThrowsAsync<ScheduledAiException>(() => w.Create())).Message.Should().Contain("can't use PulseIQ");
    }

    [Fact]
    public async Task A_saved_task_has_its_cadence_in_words_next_run_and_one_recurring_job()
    {
        var w = new World();
        var t = await w.Create();
        ScheduledAiRules.Cadence(t).Should().Be("Every Monday at 8:00 AM (UTC)");
        t.NextAt.Should().Be(new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc));
        w.Jobs.Registered[t.Key].Should().Be("0 8 * * 1");
        t.DestName.Should().Be("#airline-360");
    }

    // ------------------------------------------------------------ A11 only the creator

    [Fact]
    public async Task Someone_else_in_the_same_or_another_organization_gets_not_found()
    {
        var w = new World();
        var t = await w.Create();
        foreach (var (c, u) in new[] { (Co, Other), (99L, Me) })
        {
            (await Assert.ThrowsAsync<ScheduledAiException>(() => w.Service.GetAsync(c, u, t.Key))).Status.Should().Be(404);
            (await Assert.ThrowsAsync<ScheduledAiException>(() => w.Service.SaveAsync(c, u, t.Key, Weekly(), default))).Status.Should().Be(404);
            (await Assert.ThrowsAsync<ScheduledAiException>(() => w.Service.SetPausedAsync(c, u, t.Key, true))).Status.Should().Be(404);
            (await Assert.ThrowsAsync<ScheduledAiException>(() => w.Service.DeleteAsync(c, u, t.Key))).Status.Should().Be(404);
            (await Assert.ThrowsAsync<ScheduledAiException>(() => w.Service.RunsAsync(c, u, t.Key))).Status.Should().Be(404);
            (await Assert.ThrowsAsync<ScheduledAiException>(() => w.Runner.RunNowAsync(c, u, t.Key, default))).Status.Should().Be(404);
            (await w.Service.ListAsync(c, u)).Should().BeEmpty();
        }
        w.Store.Tasks.Should().ContainKey(t.Key);
        w.Answerer.Asked.Should().Be(0);
    }

    // ------------------------------------------------------------ A7 run now, stored run

    [Fact]
    public async Task Run_now_stores_answer_sql_time_trigger_and_delivery_and_lists_newest_first()
    {
        var w = new World();
        var t = await w.Create();
        w.Answerer.Next.Enqueue(() => Ans("first"));
        w.Answerer.Next.Enqueue(() => Ans("second"));
        var run = await w.Runner.RunNowAsync(Co, Me, t.Key, default);
        w.Now = w.Now.AddMinutes(5);
        await w.Runner.RunNowAsync(Co, Me, t.Key, default);

        run.Status.Should().Be("delivered");
        run.Trigger.Should().Be("run-now");
        run.Answer.Should().Be("first");
        run.Sql.Should().Be("SELECT 1");
        run.Delivery.Should().Be("Posted to #airline-360");
        var history = await w.Service.RunsAsync(Co, Me, t.Key);
        history.Select(r => r.Answer).Should().Equal("second", "first");
        w.Delivery.Sent.Should().Equal("first", "second");
    }

    // ------------------------------------------------------------ A8 the weekly job

    [Fact]
    public async Task The_background_job_runs_a_weekly_task_and_moves_next_run_forward_a_week()
    {
        var w = new World();
        var t = await w.Create();
        w.Now = new DateTime(2026, 12, 7, 8, 0, 5, DateTimeKind.Utc);
        w.Answerer.Next.Enqueue(() => Ans("weekly"));
        await w.Runner.RunScheduledAsync(t.Key);
        var saved = w.Store.Tasks[t.Key];
        w.Store.Runs.Single().Trigger.Should().Be("schedule");
        w.Delivery.Sent.Should().Equal("weekly");
        saved.LastRunAt.Should().Be(w.Now);
        saved.NextAt.Should().Be(new DateTime(2026, 12, 14, 8, 0, 0, DateTimeKind.Utc));
    }

    // ------------------------------------------------------------ A9 conditions

    [Fact]
    public async Task A_condition_sends_only_when_met_records_every_value_and_does_not_repeat_while_met()
    {
        var w = new World();
        var t = await w.Create(Condition(2));
        double?[] values = { 1.5, 2.5, 3.0, 2.8, 1.0, 2.2 };
        foreach (var v in values) w.Answerer.Next.Enqueue(() => Ans("rate " + v, v));
        foreach (var _ in values) { await w.Runner.RunScheduledAsync(t.Key); w.Now = w.Now.AddDays(1); }

        w.Store.Runs.Select(r => r.Value).Should().Equal(values);
        w.Store.Runs.Select(r => r.Met).Should().Equal(false, true, true, true, false, true);
        w.Store.Runs.Select(r => r.Status).Should().Equal("checked", "delivered", "checked", "checked", "checked", "delivered");
        w.Delivery.Sent.Should().Equal("rate 2.5", "rate 2.2");
        w.Store.Runs.Select(r => r.Trigger).Distinct().Should().Equal("condition");
    }

    [Fact]
    public async Task A_condition_whose_answer_has_no_number_is_a_failed_check_and_sends_nothing()
    {
        var w = new World();
        var t = await w.Create(Condition());
        w.Answerer.Next.Enqueue(() => Ans("no figure here"));
        var run = await w.Runner.RunScheduledAsync_ForTest(t.Key);
        run.Status.Should().Be("failed");
        run.Error.Should().Contain("number");
        w.Delivery.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData(">", 2, 2.1, true)] [InlineData(">", 2, 2.0, false)] [InlineData(">=", 2, 2.0, true)]
    [InlineData("<", 2, 1.9, true)] [InlineData("<=", 2, 2.1, false)] [InlineData("=", 2, 2.0, true)]
    public void Comparison_words(string op, double threshold, double value, bool met) =>
        ValuePulse.Backend.API.Services.BoardDelivery.BoardDeliveryService.Compare(value, op, threshold).Should().Be(met);

    // ------------------------------------------------------------ A10 pause / resume / edit

    [Fact]
    public async Task Pause_stops_runs_and_the_job_resume_restarts_them_and_edit_applies_on_the_next_run()
    {
        var w = new World();
        var t = await w.Create();
        await w.Service.SetPausedAsync(Co, Me, t.Key, true);
        w.Jobs.Registered.Should().BeEmpty();
        w.Store.Tasks[t.Key].NextAt.Should().BeNull();
        await w.Runner.RunScheduledAsync(t.Key);
        w.Answerer.Asked.Should().Be(0);

        await w.Service.SetPausedAsync(Co, Me, t.Key, false);
        w.Jobs.Registered[t.Key].Should().Be("0 8 * * 1");
        var edit = Weekly(); edit.Frequency = "daily"; edit.Hour = 9; edit.Question = "New question";
        await w.Service.SaveAsync(Co, Me, t.Key, edit, default);
        w.Jobs.Registered[t.Key].Should().Be("0 9 * * *");
        w.Answerer.Next.Enqueue(() => Ans("edited"));
        await w.Runner.RunScheduledAsync(t.Key);
        w.Store.Tasks[t.Key].Question.Should().Be("New question");
    }

    [Fact]
    public async Task Run_now_works_on_a_paused_task_and_leaves_it_paused()
    {
        var w = new World();
        var t = await w.Create();
        await w.Service.SetPausedAsync(Co, Me, t.Key, true);
        w.Answerer.Next.Enqueue(() => Ans("manual"));
        (await w.Runner.RunNowAsync(Co, Me, t.Key, default)).Status.Should().Be("delivered");
        w.Store.Tasks[t.Key].Paused.Should().BeTrue();
    }

    // ------------------------------------------------------------ A12 creator's access

    [Fact]
    public async Task When_the_creator_lost_access_nothing_is_sent_the_task_is_paused_with_the_reason()
    {
        var w = new World();
        var t = await w.Create();
        w.Answerer.Next.Enqueue(() => throw new ScheduledAiNoAccessException("The person who set this up can no longer use PulseIQ on Airline 360."));
        await w.Runner.RunScheduledAsync(t.Key);
        var saved = w.Store.Tasks[t.Key];
        w.Delivery.Sent.Should().BeEmpty();
        saved.Paused.Should().BeTrue();
        saved.PausedReason.Should().StartWith("Paused: no access").And.Contain("Airline 360");
        w.Store.Runs.Single().Status.Should().Be("no-access");
        w.Jobs.Registered.Should().BeEmpty();
    }

    // ------------------------------------------------------------ A13 failures

    [Fact]
    public async Task A_failed_question_is_recorded_with_a_reason_posts_nothing_and_the_next_run_still_happens()
    {
        var w = new World();
        var t = await w.Create();
        w.Answerer.Next.Enqueue(() => throw new InvalidOperationException("model timeout: secret internals"));
        w.Answerer.Next.Enqueue(() => Ans("recovered"));
        await w.Runner.RunScheduledAsync(t.Key);
        var failed = w.Store.Runs.Single();
        failed.Status.Should().Be("failed");
        failed.Error.Should().Be("PulseIQ could not answer the question this time.");
        failed.Answer.Should().BeNull();
        w.Delivery.Sent.Should().BeEmpty();
        w.Store.Tasks[t.Key].Paused.Should().BeFalse();
        w.Store.Tasks[t.Key].NextAt.Should().NotBeNull();
        w.Jobs.Registered.Should().ContainKey(t.Key);

        await w.Runner.RunScheduledAsync(t.Key);
        w.Delivery.Sent.Should().Equal("recovered");
    }

    [Fact]
    public async Task A_delivery_failure_keeps_the_answer_and_the_reason()
    {
        var w = new World();
        var t = await w.Create();
        w.Delivery.Fail = true;
        w.Answerer.Next.Enqueue(() => Ans("kept"));
        await w.Runner.RunScheduledAsync(t.Key);
        var run = w.Store.Runs.Single();
        run.Status.Should().Be("delivery-failed");
        run.Answer.Should().Be("kept");
        run.Sql.Should().Be("SELECT 1");
        run.Delivery.Should().Be("The channel no longer exists.");
        w.Store.Tasks[t.Key].LastError.Should().Be("The channel no longer exists.");
    }

    // ------------------------------------------------------------ A15 delete

    [Fact]
    public async Task Delete_removes_the_task_its_job_and_history_and_a_late_job_does_nothing()
    {
        var w = new World();
        var t = await w.Create();
        w.Answerer.Next.Enqueue(() => Ans("x"));
        await w.Runner.RunNowAsync(Co, Me, t.Key, default);
        await w.Service.DeleteAsync(Co, Me, t.Key);
        w.Store.Tasks.Should().BeEmpty();
        w.Store.Runs.Should().BeEmpty();
        w.Jobs.Registered.Should().BeEmpty();
        await w.Runner.RunScheduledAsync(t.Key); // a job that was already queued
        w.Answerer.Asked.Should().Be(1);
    }

    [Fact]
    public async Task A_task_deleted_while_its_run_is_asking_stores_no_history_and_posts_nothing()
    {
        var w = new World();
        var t = await w.Create();
        w.Answerer.Next.Enqueue(() => Ans("late"));
        w.Answerer.OnAsk = () => w.Service.DeleteAsync(Co, Me, t.Key).GetAwaiter().GetResult();
        await w.Runner.RunNowAsync(Co, Me, t.Key, default);
        w.Store.Tasks.Should().BeEmpty();
        w.Store.Runs.Should().BeEmpty();
        w.Delivery.Sent.Should().BeEmpty();
        w.Jobs.Registered.Should().BeEmpty();
    }

    // ------------------------------------------------------------ pause during a run

    [Fact]
    public async Task A_scheduled_run_whose_task_is_paused_while_it_asks_posts_nothing()
    {
        var w = new World();
        var t = await w.Create();
        w.Answerer.Next.Enqueue(() => Ans("late"));
        w.Answerer.OnAsk = () => w.Service.SetPausedAsync(Co, Me, t.Key, true).GetAwaiter().GetResult();
        await w.Runner.RunScheduledAsync(t.Key);
        w.Delivery.Sent.Should().BeEmpty();
        w.Store.Tasks[t.Key].Paused.Should().BeTrue();
        w.Store.Runs.Single().Delivered.Should().BeFalse();
    }

    [Fact]
    public async Task Run_now_still_posts_for_a_task_paused_while_it_asks()
    {
        var w = new World();
        var t = await w.Create();
        w.Answerer.Next.Enqueue(() => Ans("asked"));
        w.Answerer.OnAsk = () => w.Service.SetPausedAsync(Co, Me, t.Key, true).GetAwaiter().GetResult();
        await w.Runner.RunNowAsync(Co, Me, t.Key, default);
        w.Delivery.Sent.Should().Equal("asked");
    }

    // ------------------------------------------------------------ a failed alert is not lost

    [Fact]
    public async Task A_condition_alert_that_failed_to_deliver_is_tried_again_at_the_next_check()
    {
        var w = new World();
        var t = await w.Create(Condition(2));
        w.Answerer.Next.Enqueue(() => Ans("rate 3", 3));
        w.Answerer.Next.Enqueue(() => Ans("rate 3.1", 3.1));
        w.Delivery.Fail = true;
        await w.Runner.RunScheduledAsync(t.Key);
        w.Store.Runs.Single().Status.Should().Be("delivery-failed");
        w.Store.Tasks[t.Key].ConditionMet.Should().BeFalse();

        w.Delivery.Fail = false;
        w.Now = w.Now.AddDays(1);
        await w.Runner.RunScheduledAsync(t.Key);
        w.Delivery.Sent.Should().Equal("rate 3.1");
        w.Store.Tasks[t.Key].ConditionMet.Should().BeTrue();
    }

    // ------------------------------------------------------------ the pure rules

    [Theory]
    [InlineData("2.3%", 2.3)] [InlineData("$1,204", 1204)] [InlineData("41,016", 41016)] [InlineData(" 7 ", 7)]
    public void Numbers_as_shown_are_read(string text, double expected) => ScheduledAiRules.ParseNumber(text).Should().Be(expected);

    [Theory] [InlineData("lots")] [InlineData("")] [InlineData(null)]
    public void Text_is_not_a_number(string? text) => ScheduledAiRules.ParseNumber(text).Should().BeNull();

    [Fact]
    public void Headline_is_the_one_number_of_a_one_row_result_else_the_computed_total()
    {
        ScheduledAiRules.Headline(new() { new() { "All routes", "2.3%" } }, 99, null).Should().Be(2.3);
        ScheduledAiRules.Headline(new() { new() { "A", "1" }, new() { "B", "2" } }, 3, null).Should().Be(3);
        ScheduledAiRules.Headline(new() { new() { "A", "1" }, new() { "B", "2" } }, null, 1.5).Should().Be(1.5);
        ScheduledAiRules.Headline(new() { new() { "A", "text" } }, 3, null).Should().BeNull();
    }

    [Fact]
    public void A_measure_column_ending_in_id_or_starting_with_number_is_not_taken_for_a_label()
    {
        // 'Paid' is a measure; the ids and years beside it are labels
        ScheduledAiRules.Headline(new() { new() { "5", "12" } }, null, null, new() { "Revenue", "Paid" }).Should().BeNull();
        ScheduledAiRules.Headline(new() { new() { "2025", "12" } }, null, null, new() { "Year", "Paid" }).Should().Be(12);
        ScheduledAiRules.Headline(new() { new() { "9", "310" } }, null, null, new() { "Number of Cancelled Flights", "routeId" }).Should().Be(9);
        ScheduledAiRules.Headline(new() { new() { "9", "310" } }, null, null, new() { "airlineId", "Number of Cancelled Flights" }).Should().Be(310);
    }

    [Fact]
    public void A_year_or_id_next_to_the_measure_is_never_the_headline()
    {
        var cols = new List<string> { "flight_year", "cancelled_flights" };
        ScheduledAiRules.Headline(new() { new() { "2025", "3,066" } }, null, null, cols).Should().Be(3066);
        // without column names two numbers are ambiguous: no guess
        ScheduledAiRules.Headline(new() { new() { "2025", "3,066" } }, null, null).Should().BeNull();
        ScheduledAiRules.Headline(new() { new() { "42", "7" } }, null, null, new() { "route_id", "rate" }).Should().Be(7);
        // only a label number: nothing to check
        ScheduledAiRules.Headline(new() { new() { "2025" } }, null, null, new() { "year" }).Should().BeNull();
    }

    [Fact]
    public async Task A_condition_on_an_ambiguous_row_fails_with_a_readable_reason_and_sends_nothing()
    {
        var w = new World();
        var t = await w.Create(Condition());
        w.Answerer.Next.Enqueue(() => Ans("two numbers", null));
        await w.Runner.RunScheduledAsync(t.Key);
        var run = w.Store.Runs.Single();
        run.Status.Should().Be("failed");
        run.Error.Should().Contain("no single number");
        w.Delivery.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Nothing_is_sent_when_someone_who_would_read_it_cannot_use_the_product()
    {
        var w = new World();
        var t = await w.Create();
        w.Delivery.Audience = new() { Me, 21, 22 };
        w.Answerer.Denied.Add(22);
        w.Answerer.Next.Enqueue(() => Ans("rate"));
        await w.Runner.RunNowAsync(Co, Me, t.Key, default);
        var run = w.Store.Runs.Single();
        run.Status.Should().Be("delivery-failed");
        run.Error.Should().Contain("can't use PulseIQ");
        w.Delivery.Sent.Should().BeEmpty();
        run.Answer.Should().Be("rate"); // the answer is still stored
    }

    [Fact]
    public async Task Everyone_with_access_gets_it()
    {
        var w = new World();
        var t = await w.Create();
        w.Delivery.Audience = new() { Me, 21 };
        w.Answerer.Next.Enqueue(() => Ans("rate"));
        await w.Runner.RunNowAsync(Co, Me, t.Key, default);
        w.Delivery.Sent.Should().Equal("rate");
    }

    [Fact]
    public async Task Nothing_is_sent_when_the_creator_can_no_longer_post_in_the_channel()
    {
        var w = new World();
        var t = await w.Create();
        w.Delivery.CreatorLostChannel = true;
        w.Answerer.Next.Enqueue(() => Ans("rate"));
        await w.Runner.RunNowAsync(Co, Me, t.Key, default);
        var run = w.Store.Runs.Single();
        run.Status.Should().Be("delivery-failed");
        run.Error.Should().Contain("no longer post");
        w.Delivery.Sent.Should().BeEmpty();
    }

    /// <summary>The real answerer with only its database and agent calls replaced: records who is signed in while the answer is made.</summary>
    sealed class RecordingAnswerer(IServiceScopeFactory scopes, ClaimsPrincipal creator) : OrchestratorScheduledAiAnswerer(scopes, null!, NullLogger<OrchestratorScheduledAiAnswerer>.Instance)
    {
        public ClaimsPrincipal? SeenUser; public long? PrincipalFor; public ClaimsPrincipal? SeenAfterAwait;
        protected override Task<ClaimsPrincipal?> PrincipalAsync(long userId, long companyId, CancellationToken ct) { PrincipalFor = userId; return Task.FromResult<ClaimsPrincipal?>(creator); }
        protected override Task<bool> CanAsync(IServiceScope scope, ClaimsPrincipal principal, long productId, CancellationToken ct) => Task.FromResult(true);
        protected override async Task<ScheduledAiAnswer> AskAsCreatorAsync(IServiceScope scope, ScheduledAiTaskDoc task, CancellationToken ct)
        {
            var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
            SeenUser = accessor.HttpContext?.User;
            await Task.Delay(1, ct);
            SeenAfterAwait = accessor.HttpContext?.User;
            return new ScheduledAiAnswer { Text = "ok" };
        }
    }

    [Fact]
    public async Task The_answer_is_made_as_the_creator_and_the_sign_in_is_removed_afterwards()
    {
        var services = new ServiceCollection().AddSingleton<IHttpContextAccessor, HttpContextAccessor>().BuildServiceProvider();
        var creator = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, "11") }, "test"));
        var answerer = new RecordingAnswerer(services.GetRequiredService<IServiceScopeFactory>(), creator);
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        await answerer.AskAsync(new ScheduledAiTaskDoc { Key = "k", CreatedById = 11, CompanyId = Co, ProductId = 5, Question = "q" }, default);
        answerer.PrincipalFor.Should().Be(11);
        answerer.SeenUser.Should().BeSameAs(creator);
        answerer.SeenAfterAwait.Should().BeSameAs(creator);
        accessor.HttpContext.Should().BeNull();
    }

    [Fact]
    public void The_answer_text_sql_and_table_are_read_out_of_the_chat_chunks_including_tabs()
    {
        var json = JsonDocument.Parse("""
            [
              {"type":"markdown","data":"3 routes had the most cancellations."},
              {"type":"html","data":"<p>See the table &amp; chart.</p>"},
              {"type":"tabs","data":[
                 {"type":"sql","data":"SELECT route, rate FROM t"},
                 {"type":"table","data":{"columns":["route","rate"],"rows":[["A-B","2.3%"],["C-D","1.1%"]]}}
              ]}
            ]
            """).RootElement;
        var a = ScheduledAiRules.Extract(json);
        a.Text.Should().Contain("3 routes").And.Contain("See the table & chart.");
        a.Sql.Should().Be("SELECT route, rate FROM t");
        a.Columns.Should().Equal("route", "rate");
        a.Rows.Should().HaveCount(2);
    }

    [Fact]
    public void A_markdown_table_in_the_answer_text_becomes_plain_lines()
    {
        var text = ScheduledAiRules.PlainTables("Total.\n\n| cancelled_flight_count | route |\n| --- | --- |\n| 3066 | A-B |\n\nDone.");
        text.Should().Be("Total.\n\n• cancelled flight count: 3066 · route: A-B\n\nDone.");
    }

    [Fact]
    public void The_message_names_the_task_holds_the_answer_and_links_back()
    {
        var t = new ScheduledAiTaskDoc { Name = "Weekly cancellations", Question = "q?", Key = "k1" };
        var m = ScheduledAiRules.Message(t, Ans("It was 2.3%."), new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc), "https://app/pulseiq?scheduled=k1", null, false);
        m.Should().Contain("Weekly cancellations").And.Contain("It was 2.3%.").And.Contain("• route: A-B").And.Contain("https://app/pulseiq?scheduled=k1");
    }

    // ------------------------------------------------------------ review fixes: condition number range

    [Theory]
    [InlineData("1e400")]           // a JSON number too large for a double
    [InlineData("1e16")]            // finite but beyond any sane threshold
    [InlineData("-1e16")]
    [InlineData("\"NaN\"")]
    [InlineData("\"Infinity\"")]
    [InlineData("\"-Infinity\"")]
    [InlineData("\"1e400\"")]
    public async Task A_condition_number_that_is_not_finite_or_out_of_range_is_refused_and_nothing_is_saved(string json)
    {
        var w = new World();
        var input = Condition(); input.ConditionValue = JsonDocument.Parse(json).RootElement;
        var ex = await Assert.ThrowsAsync<ScheduledAiException>(() => w.Create(input));
        ex.Status.Should().Be(400);
        ex.Message.Should().Contain("number between");
        w.Store.Tasks.Should().BeEmpty();
        w.Jobs.Registered.Should().BeEmpty();
    }

    [Theory]
    [InlineData("1e15", 1e15)]
    [InlineData("-1e15", -1e15)]
    [InlineData("\"2.3%\"", 2.3)]
    [InlineData("0", 0)]
    public void Condition_numbers_within_range_are_kept(string json, double expected) =>
        ScheduledAiRules.ConditionNumber(JsonDocument.Parse(json).RootElement).Should().Be(expected);

    // ------------------------------------------------------------ review fixes: pause or delete during a post

    [Fact]
    public async Task A_pause_that_comes_while_the_answer_is_posted_waits_for_it_and_later_jobs_post_nothing()
    {
        var w = new World();
        var t = await w.Create();
        w.Answerer.Next.Enqueue(() => Ans("first"));
        Task? pausing = null;
        var pausedDuringPost = true;
        w.Delivery.OnDeliver = () =>
        {
            pausing = Task.Run(() => w.Service.SetPausedAsync(Co, Me, t.Key, true));
            Thread.Sleep(150);
            pausedDuringPost = pausing.IsCompleted; // must still be waiting for the post
        };
        await w.Runner.RunScheduledAsync(t.Key);
        await pausing!;
        pausedDuringPost.Should().BeFalse();
        w.Store.Tasks[t.Key].Paused.Should().BeTrue(); // the run's record did not undo the pause
        w.Jobs.Registered.Should().NotContainKey(t.Key);

        w.Delivery.OnDeliver = null;
        w.Answerer.Next.Enqueue(() => Ans("second"));
        await w.Runner.RunScheduledAsync(t.Key); // a job that was already queued
        await w.Runner.RunAsync(w.Store.Tasks[t.Key], "schedule", default); // or one already past its first check
        w.Delivery.Sent.Should().Equal("first");
    }

    [Fact]
    public async Task A_delete_that_comes_while_the_answer_is_posted_waits_and_leaves_no_task_job_or_history()
    {
        var w = new World();
        var t = await w.Create();
        w.Answerer.Next.Enqueue(() => Ans("first"));
        Task? deleting = null;
        var deletedDuringPost = true;
        w.Delivery.OnDeliver = () =>
        {
            deleting = Task.Run(() => w.Service.DeleteAsync(Co, Me, t.Key));
            Thread.Sleep(150);
            deletedDuringPost = deleting.IsCompleted;
        };
        await w.Runner.RunScheduledAsync(t.Key);
        await deleting!;
        deletedDuringPost.Should().BeFalse();
        w.Store.Tasks.Should().BeEmpty();
        w.Store.Runs.Should().BeEmpty();
        w.Jobs.Registered.Should().BeEmpty();
    }

    [Fact]
    public async Task Two_checks_of_one_condition_at_the_same_time_send_one_alert()
    {
        var w = new World();
        var t = await w.Create(Condition(2));
        w.Answerer.Next.Enqueue(() => Ans("rate 3", 3));
        w.Answerer.Next.Enqueue(() => Ans("rate 3", 3));
        var second = Task.CompletedTask;
        w.Delivery.OnDeliver = () =>
        {
            w.Delivery.OnDeliver = null;
            second = Task.Run(() => w.Runner.RunScheduledAsync(t.Key));
            Thread.Sleep(150);
        };
        await w.Runner.RunScheduledAsync(t.Key);
        await second;
        w.Delivery.Sent.Should().Equal("rate 3");
        w.Store.Runs.Should().HaveCount(2);
        w.Store.Runs.Count(r => r.Delivered).Should().Be(1);
    }

    // ------------------------------------------------------------ review fixes: a cancelled Run now is still recorded

    [Fact]
    public async Task A_run_now_cancelled_while_asking_is_stored_as_failed_with_the_reason_and_posts_nothing()
    {
        var w = new World();
        var t = await w.Create();
        using var cts = new CancellationTokenSource();
        w.Answerer.Next.Enqueue(() => { cts.Cancel(); throw new OperationCanceledException(cts.Token); });
        var run = await w.Runner.RunNowAsync(Co, Me, t.Key, cts.Token);
        run.Status.Should().Be("failed");
        run.Error.Should().Contain("cancelled");
        w.Store.Runs.Should().ContainSingle(r => r.Trigger == "run-now" && r.Status == "failed");
        w.Store.Tasks[t.Key].LastStatus.Should().Be("failed");
        w.Delivery.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task A_run_now_cancelled_while_delivering_keeps_the_answer_and_the_reason()
    {
        var w = new World();
        var t = await w.Create();
        using var cts = new CancellationTokenSource();
        w.Answerer.Next.Enqueue(() => Ans("rate"));
        w.Delivery.OnDeliver = () => { cts.Cancel(); throw new OperationCanceledException(cts.Token); };
        var run = await w.Runner.RunNowAsync(Co, Me, t.Key, cts.Token);
        run.Status.Should().Be("delivery-failed");
        run.Error.Should().Contain("cancelled");
        w.Store.Runs.Single().Answer.Should().Be("rate");
    }

    // ------------------------------------------------------------ review fixes: the real CollabIQ delivery

    /// <summary>The real delivery with only its CollabIQ lookups replaced (no database, chat or mail service behind it).</summary>
    sealed class LookupDelivery(Dictionary<long, string> mailboxes, bool creatorCanPost) : CollabScheduledAiDelivery(null!, null!, null!, new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build())
    {
        protected override Task<string?> MailAddressAsync(long companyId, long userId, CancellationToken ct) => Task.FromResult(mailboxes.GetValueOrDefault(userId));
        protected override Task<bool> CreatorCanPostAsync(ScheduledAiTaskDoc t, Guid channelId, CancellationToken ct) => Task.FromResult(creatorCanPost);
    }

    static ScheduledAiTaskDoc Mail(long to) => new() { Key = "k1", CompanyId = Co, CreatedById = Me, DestKind = "email", PersonId = to, Name = "n", Question = "q" };

    [Fact]
    public async Task Mail_to_a_person_without_a_mailbox_fails_and_creates_none()
    {
        // the mail service is absent: creating a mailbox (or sending) would throw something other than a delivery failure
        var d = new LookupDelivery(new() { [Me] = "me@acme.test" }, true);
        var ex = await Assert.ThrowsAsync<CollabDeliveryException>(() => d.DeliverAsync(Mail(21), Ans("a"), DateTime.UtcNow, null, false, default));
        ex.Message.Should().Contain("no CollabIQ mailbox");
    }

    [Fact]
    public async Task Mail_from_a_creator_without_a_mailbox_fails_and_creates_none()
    {
        var d = new LookupDelivery(new() { [21] = "dana@acme.test" }, true);
        var ex = await Assert.ThrowsAsync<CollabDeliveryException>(() => d.DeliverAsync(Mail(21), Ans("a"), DateTime.UtcNow, null, false, default));
        ex.Message.Should().Contain("set this up has no CollabIQ mailbox");
    }

    [Fact]
    public async Task A_channel_post_does_not_depend_on_each_members_access_only_on_the_creator_posting_there()
    {
        var channel = new ScheduledAiTaskDoc { Key = "k1", CompanyId = Co, CreatedById = Me, DestKind = "channel", ChannelId = Guid.NewGuid().ToString() };
        // no database behind it: the channel's members are not looked up
        (await new LookupDelivery(new(), true).AudienceAsync(channel, default)).Should().BeEmpty();
        var ex = await Assert.ThrowsAsync<CollabDeliveryException>(() => new LookupDelivery(new(), false).AudienceAsync(channel, default));
        ex.Message.Should().Contain("no longer post");
        // a direct message or mail still names its one reader, whose access is checked before sending
        (await new LookupDelivery(new(), true).AudienceAsync(Mail(21), default)).Should().Equal(21);
    }

    [Theory]
    [InlineData(null, "/?scheduled=k1")]
    [InlineData("", "/?scheduled=k1")]
    [InlineData("https://vp.example.com/", "https://vp.example.com/?scheduled=k1")]
    public void The_link_back_uses_the_app_address_or_stays_inside_the_app_never_localhost(string? appUrl, string expected) =>
        ScheduledAiRules.TaskUrl(appUrl, "k1").Should().Be(expected);
}

static class RunnerTestExtensions
{
    /// <summary>Runs the scheduled job and returns the run it stored.</summary>
    public static async Task<ScheduledAiRunDoc> RunScheduledAsync_ForTest(this ScheduledAiTaskRunner r, string key)
    {
        await r.RunScheduledAsync(key);
        var field = typeof(ScheduledAiTaskRunner).GetField("_store", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var store = (IScheduledAiStore)field.GetValue(r)!;
        return (await store.RunsAsync(key, 1)).Single();
    }
}
