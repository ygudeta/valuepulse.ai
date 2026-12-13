using FluentAssertions;
using ValuePulse.Backend.API.Hubs;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.DB;

namespace ValuePulse.Backend.IntegrationTests.Tests.Services;

/// <summary>Answer accuracy evals: validation, tolerance, ground truth, errors, history, schedule and isolation rules.</summary>
public class PulseIqEvalTests
{
    private static BenchmarkItemDoc Value(double expected, double? tol, string? mode = "absolute") =>
        new() { Key = "q1", Question = "How many superheroes are there?", Expectation = "value", ExpectedValue = expected, Tolerance = tol, ToleranceMode = mode };

    private static BenchmarkItemDoc Sql(string sql) =>
        new() { Key = "q2", Question = "Which publisher has the most superheroes?", Expectation = "sql", GroundTruthSql = sql };

    private static EvalAgentAnswer Answer(double total, long rows = 1, string? label = null, string sql = "SELECT 1") =>
        new() { Success = true, GeneratedSql = sql, Figures = new AnswerFiguresDto { Rows = rows, Total = total, Max = total, MaxLabel = label } };

    private static QueryModel Rows(params object[][] rows) =>
        new() { Success = true, Output = new OutputModel { Rows = new RowDataModel { Data = rows.Select(r => r.ToList()).ToList() } } };

    // ---------------------------------------------------------------- A4 validation

    [Theory]
    [InlineData("SELECT COUNT(*) FROM superhero")]
    [InlineData("select publisher_name, count(*) c from superhero group by 1 order by c desc limit 1;")]
    [InlineData("WITH t AS (SELECT 1 AS x) SELECT x FROM t")]
    [InlineData("SELECT 'delete me; drop table x' AS note")]
    [InlineData("SELECT 1 -- delete everything\n")]
    public void Read_only_selects_are_accepted(string sql) => PulseIqEvalLogic.ValidateGroundTruthSql(sql).Should().BeNull();

    [Theory]
    [InlineData("DELETE FROM superhero")]
    [InlineData("SELECT 1; SELECT 2")]
    [InlineData("SELECT 1; DROP TABLE superhero")]
    [InlineData("UPDATE superhero SET x = 1")]
    [InlineData("WITH d AS (DELETE FROM superhero RETURNING *) SELECT * FROM d")]
    [InlineData("SELECT * INTO backup FROM superhero")]
    [InlineData("")]
    [InlineData("   ")]
    public void Anything_but_one_read_only_select_is_refused_with_a_message(string sql) =>
        PulseIqEvalLogic.ValidateGroundTruthSql(sql).Should().NotBeNullOrWhiteSpace();

    [Fact]
    public void A_negative_tolerance_and_too_many_questions_are_refused()
    {
        PulseIqEvalLogic.ValidateQuestion(Value(10, -1), 0).Should().Contain("0 or more");
        PulseIqEvalLogic.ValidateQuestion(Value(10, 0), 0).Should().BeNull();
        PulseIqEvalLogic.ValidateQuestion(Value(10, 1), PulseIqEvalLogic.MaxQuestions).Should().Contain("50");
        PulseIqEvalLogic.ValidateQuestion(Value(10, 1), PulseIqEvalLogic.MaxQuestions - 1).Should().BeNull();
        PulseIqEvalLogic.ValidateQuestion(new BenchmarkItemDoc { Question = "", Expectation = "value", ExpectedValue = 1 }, 0).Should().NotBeNull();
        PulseIqEvalLogic.ValidateQuestion(Sql("DELETE FROM x"), 0).Should().NotBeNull();
    }

    // ---------------------------------------------------------------- A7 tolerance

    [Theory]
    [InlineData(100, 100, 0, "absolute", true)]
    [InlineData(100, 101, 0, "absolute", false)]
    [InlineData(100, 100.00000000001, 0, "absolute", true)]
    [InlineData(100, 100.001, 0, "absolute", false)]
    [InlineData(100, 102, 2, "absolute", true)]
    [InlineData(100, 102.5, 2, "absolute", false)]
    [InlineData(100, 98, 2, "percent", true)]
    [InlineData(100, 97.9, 2, "percent", false)]
    [InlineData(100, 101, 0, "percent", false)]
    [InlineData(-50, -51, 2, "percent", true)]
    public void Tolerance_in_absolute_and_percent_modes(double expected, double actual, double tol, string mode, bool ok) =>
        PulseIqEvalLogic.WithinTolerance(expected, actual, tol, mode).Should().Be(ok);

    [Fact]
    public async Task A_value_within_tolerance_passes_and_outside_fails()
    {
        var pass = await PulseIqEvalLogic.EvaluateAsync(Value(731, 1, "absolute"), () => Task.FromResult(Answer(730)), _ => throw new InvalidOperationException());
        pass.Status.Should().Be("pass");
        pass.GeneratedSql.Should().Be("SELECT 1");
        pass.Expected.Should().Contain("731");

        var fail = await PulseIqEvalLogic.EvaluateAsync(Value(731, 0), () => Task.FromResult(Answer(730)), _ => throw new InvalidOperationException());
        fail.Status.Should().Be("fail");
        fail.Reason.Should().Contain("outside");
        fail.Actual.Should().Be("730");
    }

    // ---------------------------------------------------------------- A8 ground truth and errors

    [Fact]
    public async Task Ground_truth_sql_is_run_and_compared_with_the_agents_answer()
    {
        string? ran = null;
        var truth = Rows(new object[] { "Marvel Comics", 388L }, new object[] { "DC Comics", 215L });
        var same = await PulseIqEvalLogic.EvaluateAsync(Sql("SELECT publisher, COUNT(*) FROM s GROUP BY 1"),
            () => Task.FromResult(new EvalAgentAnswer
            {
                Success = true, GeneratedSql = "SELECT p, n FROM x",
                Figures = new AnswerFiguresDto { Rows = 2, Total = 603, Max = 388, MaxLabel = "Marvel Comics" },
            }),
            s => { ran = s; return Task.FromResult(truth); });
        ran.Should().Be("SELECT publisher, COUNT(*) FROM s GROUP BY 1");
        same.Status.Should().Be("pass");
        same.GroundTruthSql.Should().NotBeNull();
        same.Expected.Should().Contain("388").And.Contain("Marvel Comics");

        var wrong = await PulseIqEvalLogic.EvaluateAsync(Sql("SELECT publisher, COUNT(*) FROM s GROUP BY 1"),
            () => Task.FromResult(new EvalAgentAnswer
            {
                Success = true, GeneratedSql = "SELECT p, n FROM x",
                Figures = new AnswerFiguresDto { Rows = 2, Total = 603, Max = 388, MaxLabel = "DC Comics" },
            }),
            _ => Task.FromResult(truth));
        wrong.Status.Should().Be("fail");
        wrong.Reason.Should().Contain("top row");
        wrong.GeneratedSql.Should().Be("SELECT p, n FROM x");
    }

    [Fact]
    public async Task An_unrunnable_ground_truth_or_a_failed_agent_is_an_error_never_a_pass()
    {
        var bad = await PulseIqEvalLogic.EvaluateAsync(Sql("SELECT nope FROM nowhere"),
            () => Task.FromResult(Answer(1)),
            _ => Task.FromResult(new QueryModel { Success = false, ErrorMessage = "relation \"nowhere\" does not exist" }));
        bad.Status.Should().Be("error");
        bad.Reason.Should().Contain("ground-truth SQL could not run");

        var thrown = await PulseIqEvalLogic.EvaluateAsync(Sql("SELECT 1"), () => Task.FromResult(Answer(1)), _ => throw new TimeoutException("warehouse timed out"));
        thrown.Status.Should().Be("error");

        var noAnswer = await PulseIqEvalLogic.EvaluateAsync(Sql("SELECT 1"),
            () => Task.FromResult(new EvalAgentAnswer { Success = false }), _ => Task.FromResult(Rows(new object[] { 1L })));
        noAnswer.Status.Should().Be("error");

        var agentThrows = await PulseIqEvalLogic.EvaluateAsync(Value(1, 0), () => throw new InvalidOperationException("boom"), _ => throw new InvalidOperationException());
        agentThrows.Status.Should().Be("error");

        var unsafeSql = await PulseIqEvalLogic.EvaluateAsync(Sql("DROP TABLE superhero"), () => Task.FromResult(Answer(1)),
            _ => throw new InvalidOperationException("must not run"));
        unsafeSql.Status.Should().Be("error");

        var noNumber = await PulseIqEvalLogic.EvaluateAsync(Value(1, 0), () => Task.FromResult(new EvalAgentAnswer { Success = true }), _ => throw new InvalidOperationException());
        noNumber.Status.Should().Be("fail");
    }

    [Theory]
    [InlineData(755, 750)]
    [InlineData(750, 743)]
    [InlineData(1990, 2005)]
    [InlineData(670, 667)]
    [InlineData(1_000_000_000_000, 1_000_000_000_001)]
    [InlineData(0.5, 0.5001)]
    public async Task A_sql_ground_truth_that_differs_from_the_answer_fails_however_close(double truth, double answered)
    {
        var r = await PulseIqEvalLogic.EvaluateAsync(Sql("SELECT COUNT(*) FROM superhero"),
            () => Task.FromResult(Ran(Rows(new object[] { answered }))), _ => Task.FromResult(Rows(new object[] { truth })));
        r.Status.Should().Be("fail");
        r.Reason.Should().Contain($"total {PulseIqEvalLogic.FormatNumber(truth)} → {PulseIqEvalLogic.FormatNumber(answered)}");
    }

    [Fact]
    public void Ground_truth_comparison_forgives_only_floating_point_noise()
    {
        static AnswerFiguresDto F(double v) => new() { Rows = 1, Total = v, Max = v };
        PulseIqEvalLogic.CompareFigures(F(0.3), F(0.1 + 0.2)).Status.Should().Be("pass");
        PulseIqEvalLogic.CompareFigures(F(1234567.89), F(1234567.89 + 1e-9)).Status.Should().Be("pass");
        PulseIqEvalLogic.CompareFigures(F(0), F(0)).Status.Should().Be("pass");

        // a difference too small for the usual four decimals is still written out, not shown as two equal numbers
        var (status, reason) = PulseIqEvalLogic.CompareFigures(F(0.123456), F(0.123457));
        status.Should().Be("fail");
        reason.Should().Contain("total 0.123456 → 0.123457");
    }

    [Fact]
    public void Figures_of_a_query_result_use_the_last_numeric_column_and_label_the_top_row()
    {
        var f = PulseIqEvalLogic.FiguresOf(Rows(new object[] { "DC Comics", 215L }, new object[] { "Marvel Comics", 388L }))!;
        f.Rows.Should().Be(2);
        f.Total.Should().Be(603);
        f.Max.Should().Be(388);
        f.MaxLabel.Should().Be("Marvel Comics");
        PulseIqEvalLogic.FiguresOf(Rows(new object[] { 731L }))!.Total.Should().Be(731);
    }

    // ---------------------------------------------------------------- A15 legacy items

    [Fact]
    public async Task A_legacy_benchmark_item_counts_as_accepted_figures_and_still_runs()
    {
        var legacy = new BenchmarkItemDoc { Key = "old", Question = "Revenue by region?", Expected = new AnswerFiguresDto { Rows = 4, Total = 1000, Max = 400 } };
        PulseIqEvalLogic.TypeOf(legacy).Should().Be("figures");
        PulseIqEvalLogic.ValidateQuestion(legacy, 3).Should().BeNull();

        var ok = await PulseIqEvalLogic.EvaluateAsync(legacy,
            () => Task.FromResult(new EvalAgentAnswer { Success = true, Figures = new AnswerFiguresDto { Rows = 4, Total = 1005, Max = 401 } }), _ => throw new InvalidOperationException());
        ok.Status.Should().Be("pass");
        var changed = await PulseIqEvalLogic.EvaluateAsync(legacy,
            () => Task.FromResult(new EvalAgentAnswer { Success = true, Figures = new AnswerFiguresDto { Rows = 5, Total = 1000, Max = 400 } }), _ => throw new InvalidOperationException());
        changed.Status.Should().Be("fail");
    }

    // ---------------------------------------------------------------- A9, A10 history

    private static EvalRunDoc Run(string key, DateTime at, params (string q, string status)[] results)
    {
        var r = new EvalRunDoc { Key = key, StartedAt = at, Status = "done", Results = results.Select(x => new EvalResultDoc { QuestionKey = x.q, Question = "Q " + x.q, Status = x.status }).ToList() };
        PulseIqEvalLogic.Tally(r);
        return r;
    }

    [Fact]
    public void Counts_and_changes_between_the_last_two_runs()
    {
        var prev = Run("a", DateTime.UtcNow.AddHours(-1), ("1", "pass"), ("2", "pass"), ("3", "fail"));
        var last = Run("b", DateTime.UtcNow, ("1", "pass"), ("2", "fail"), ("3", "pass"), ("4", "error"));
        last.Passed.Should().Be(2); last.Failed.Should().Be(1); last.Errors.Should().Be(1); last.Total.Should().Be(4);

        var changes = PulseIqEvalLogic.Changes(last, prev);
        changes.Select(c => (c.QuestionKey, c.From, c.To)).Should().BeEquivalentTo(new[] { ("2", "pass", "fail"), ("3", "fail", "pass") });
        PulseIqEvalLogic.Changes(last, null).Should().BeEmpty();
    }

    [Fact]
    public void Only_the_latest_90_runs_are_kept()
    {
        var start = DateTime.UtcNow;
        var runs = Enumerable.Range(0, 95).Select(i => Run("r" + i, start.AddMinutes(-i), ("1", "pass"))).ToList();
        var drop = PulseIqEvalLogic.RunsToPrune(runs);
        drop.Should().HaveCount(5).And.BeEquivalentTo(new[] { "r90", "r91", "r92", "r93", "r94" });
        PulseIqEvalLogic.RunsToPrune(runs.Take(90)).Should().BeEmpty();
    }

    // ---------------------------------------------------------------- A11, A12 schedule

    [Fact]
    public void A_due_schedule_runs_for_a_user_who_can_update_and_pauses_for_one_who_cannot()
    {
        var now = new DateTime(2026, 12, 11, 10, 0, 0, DateTimeKind.Utc);
        var due = new EvalScheduleDoc { Frequency = "daily", NextRunAt = now.AddMinutes(-1) };
        PulseIqEvalLogic.Decide(due, true, now).Should().Be(PulseIqEvalLogic.ScheduleAction.Run);
        PulseIqEvalLogic.Decide(due, false, now).Should().Be(PulseIqEvalLogic.ScheduleAction.Pause);
        PulseIqEvalLogic.Decide(new EvalScheduleDoc { Frequency = "weekly", NextRunAt = now.AddHours(1) }, true, now).Should().Be(PulseIqEvalLogic.ScheduleAction.Skip);
        PulseIqEvalLogic.Decide(new EvalScheduleDoc { Frequency = "off", NextRunAt = now.AddHours(-1) }, true, now).Should().Be(PulseIqEvalLogic.ScheduleAction.Skip);

        PulseIqEvalLogic.NextRun("daily", now).Should().Be(now.AddDays(1));
        PulseIqEvalLogic.NextRun("weekly", now).Should().Be(now.AddDays(7));
        PulseIqEvalLogic.NextRun("off", now).Should().BeNull();
    }

    // ---------------------------------------------------------------- A13 isolation

    [Fact]
    public void A_record_belongs_to_a_product_only_for_the_same_company_and_product()
    {
        PulseIqEvalLogic.Belongs(1, 10, 1, 10).Should().BeTrue();
        PulseIqEvalLogic.Belongs(1, 11, 1, 10).Should().BeFalse();
        PulseIqEvalLogic.Belongs(2, 10, 1, 10).Should().BeFalse();
    }

    // ---------------------------------------------------------------- the answer's value is read from what its SQL returns

    private static EvalAgentAnswer Ran(QueryModel result) => new() { Success = true, GeneratedSql = "SELECT COUNT(*) FROM superhero", Result = result };

    [Fact]
    public async Task A_plain_count_with_no_reported_figures_passes_value_and_sql_questions()
    {
        var count = Rows(new object[] { 750L });
        var value = await PulseIqEvalLogic.EvaluateAsync(Value(750, 0), () => Task.FromResult(Ran(count)), _ => throw new InvalidOperationException());
        value.Status.Should().Be("pass");
        value.Actual.Should().Be("750");

        var sql = await PulseIqEvalLogic.EvaluateAsync(Sql("SELECT COUNT(*) FROM superhero"), () => Task.FromResult(Ran(count)), _ => Task.FromResult(count));
        sql.Status.Should().Be("pass");

        var off = await PulseIqEvalLogic.EvaluateAsync(Value(700, 1), () => Task.FromResult(Ran(count)), _ => throw new InvalidOperationException());
        off.Status.Should().Be("fail");

        var unreadable = await PulseIqEvalLogic.EvaluateAsync(Value(750, 0),
            () => Task.FromResult(Ran(new QueryModel { Success = false })), _ => throw new InvalidOperationException());
        unreadable.Status.Should().Be("fail");
    }

    [Fact]
    public async Task A_text_answer_never_passes_on_row_count_alone()
    {
        var truth = Rows(new object[] { "Marvel Comics" });
        async Task<string> With(EvalAgentAnswer a) =>
            (await PulseIqEvalLogic.EvaluateAsync(Sql("SELECT publisher_name FROM p LIMIT 1"), () => Task.FromResult(a), _ => Task.FromResult(truth))).Status;

        (await With(Ran(Rows(new object[] { "DC Comics" })))).Should().Be("fail");
        (await With(Ran(Rows(new object[] { "marvel comics", 388L })))).Should().Be("pass");
        (await With(new EvalAgentAnswer { Success = true, Figures = new AnswerFiguresDto { Rows = 1 } })).Should().Be("fail");
    }

    [Theory]
    [InlineData("SELECT nextval('s')")]
    [InlineData("SELECT \"pg_sleep\"(100)")]
    [InlineData("SELECT set_config('role', 'admin', false)")]
    [InlineData("SELECT * FROM dblink('h', 'x') AS t(a int)")]
    [InlineData("SELECT '--'; DROP TABLE superhero")]
    [InlineData("SELECT $$'$$; DROP TABLE superhero; --'")]
    [InlineData("SELECT /* /* */ ' */ 1; DROP TABLE superhero; --'")]
    [InlineData("SELECT E'a\\'' ; drop table superhero; --'")]
    [InlineData("SELECT 1 /*!50000 , sleep(9) */")]
    [InlineData("SELECT 1 # '\n; DROP TABLE superhero; -- '")]
    public void Selects_that_could_do_more_than_read_are_refused(string sql) =>
        PulseIqEvalLogic.ValidateGroundTruthSql(sql).Should().NotBeNullOrWhiteSpace();

    [Fact]
    public void A_scheduled_run_acts_with_the_persons_current_role_or_not_at_all()
    {
        var user = new UserDB { Id = 7, CompanyId = 2, RoleId = 3, Status = "active", Name = "factory-test", Email = "factory-test@example.com" };
        var role = new RoleDB { Id = 3, Name = "Analyst", Scopes = new() { ["products"] = new() { "productUpdate" } } };

        var principal = PulseIqEvalLogic.SchedulePrincipal(user, role, 2)!;
        principal.FindFirst("company_id")!.Value.Should().Be("2");
        principal.HasClaim("scope", "products:productUpdate").Should().BeTrue();

        PulseIqEvalLogic.SchedulePrincipal(user, role, 99).Should().BeNull();
        PulseIqEvalLogic.SchedulePrincipal(null, role, 2).Should().BeNull();
        user.Status = "disabled";
        PulseIqEvalLogic.SchedulePrincipal(user, role, 2).Should().BeNull();
        typeof(EvalScheduleDoc).GetProperty("Claims").Should().BeNull();
    }

    [Fact]
    public void A_run_that_breaks_is_closed_with_errors_not_left_running()
    {
        var run = Run("x", DateTime.UtcNow, ("1", "pass"), ("2", "running"));
        run.Status = "running";
        PulseIqEvalLogic.Abandon(run, DateTime.UtcNow);
        run.Status.Should().Be("done");
        run.FinishedAt.Should().NotBeNull();
        (run.Passed, run.Errors).Should().Be((1, 1));
    }
}
