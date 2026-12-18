using Valuepulse.Backend.Agents.Pipeline;

namespace Valuepulse.Backend.Agents.Tests
{
    /// <summary>
    /// "PulseIQ checks its own numbers": a set of superhero questions run through the answer check, the assumption chips
    /// and the readings. The warehouse is a small in-memory superhero set (5 heroes, 4 of them with powers, 8 hero-power
    /// rows) answering the check queries the way a real database would.
    /// </summary>
    public class AnswerCheckTests
    {
        private record Hero(int Id, int Pub, double Height, int Powers);
        private static readonly Hero[] Heroes =
        {
            new(1, 1, 180, 3), new(2, 1, 170, 2), new(3, 2, 200, 1), new(4, 2, 160, 2), new(5, 2, 150, 0),
        };

        /// <summary>Answers the second-method queries from the in-memory heroes; records every query it was asked.</summary>
        private sealed class Warehouse
        {
            public readonly List<string> Asked = new();
            public bool Fail;
            public TimeSpan Delay = TimeSpan.Zero;
            /// <summary>When set, the grouped parts query reports this many more than the ungrouped total.</summary>
            public double PartsExtra;

            public async Task<double?[]?> Query(string sql, CancellationToken ct)
            {
                lock (Asked) Asked.Add(sql);
                if (Delay > TimeSpan.Zero) await Task.Delay(Delay, ct);
                if (Fail) return null;
                var joined = sql.Contains("JOIN hero_power", StringComparison.OrdinalIgnoreCase);
                var rows = joined ? Heroes.Sum(h => h.Powers) : Heroes.Length;
                if (sql.StartsWith("SELECT COUNT(*), COUNT(DISTINCT", StringComparison.OrdinalIgnoreCase))
                    return new double?[] { rows, joined ? Heroes.Count(h => h.Powers > 0) : Heroes.Length };
                if (sql.Contains("SELECT SUM(d.v) FROM (SELECT DISTINCT", StringComparison.OrdinalIgnoreCase))
                    return new double?[] { Heroes.Where(h => h.Powers > 0).Sum(h => h.Height) };
                if (sql.Contains("SELECT SUM(p.m)", StringComparison.OrdinalIgnoreCase))
                {
                    var total = Total(sql, joined);
                    return new double?[] { total + PartsExtra, total };
                }
                if (sql.Contains("FROM (SELECT", StringComparison.OrdinalIgnoreCase) && sql.Contains(") t"))
                    return new double?[] { Total(sql, joined), rows };
                return new double?[] { Total(sql, joined) };
            }

            private static double Total(string sql, bool joined) =>
                sql.Contains("SUM(s.height_cm)", StringComparison.OrdinalIgnoreCase) || sql.Contains("SUM(t.c)", StringComparison.OrdinalIgnoreCase) && sql.Contains("height")
                    ? Heroes.Sum(h => h.Height * (joined ? h.Powers : 1))
                    : joined ? Heroes.Sum(h => h.Powers) : Heroes.Length;
        }

        private static readonly TimeSpan Budget = TimeSpan.FromSeconds(3);

        private static Task<AnswerCheckResult> Check(string sql, Warehouse w, TimeSpan? budget = null) =>
            AnswerCheck.RunAsync(sql, w.Query, budget ?? Budget);

        // --- A11: a set of superhero questions ------------------------------------------------------------------

        [Fact]
        public async Task Clean_total_of_heroes_is_checked()
        {
            var r = await Check("SELECT COUNT(*) FROM superhero s", new Warehouse());
            r.Status.Should().Be("checked");
            r.Answer.Should().Be(5);
            r.Second.Should().Be(5);
            r.Rows.Should().Be(5);
        }

        [Fact]
        public async Task Clean_total_with_filter_is_checked()
        {
            var r = await Check("SELECT SUM(s.height_cm) FROM superhero s WHERE s.height_cm > 0", new Warehouse());
            r.Status.Should().Be("checked");
            r.Method.Should().Contain("Recount");
        }

        [Fact]
        public async Task Join_that_fans_out_is_flagged_for_a_count()
        {
            var r = await Check("SELECT COUNT(*) FROM superhero s JOIN hero_power hp ON s.id = hp.hero_id", new Warehouse());
            r.Status.Should().Be("differs");
            r.Rows.Should().Be(8);
            r.DistinctRows.Should().Be(4);
            r.Answer.Should().Be(8);
            r.Second.Should().Be(4);
            r.Difference.Should().Be(4);
            r.Reason.Should().Contain("hero power").And.Contain("8").And.Contain("4");
        }

        [Fact]
        public async Task Join_that_fans_out_is_flagged_for_a_sum_and_the_number_is_not_changed()
        {
            var r = await Check("SELECT SUM(s.height_cm) FROM superhero s JOIN hero_power hp ON s.id = hp.hero_id", new Warehouse());
            r.Status.Should().Be("differs");
            r.Answer.Should().Be(1400); // what the answer shows stays
            r.Second.Should().Be(710);  // what each hero counted once gives
            r.Difference.Should().Be(690);
        }

        [Fact]
        public async Task Fan_out_under_a_grouping_by_the_base_table_is_flagged()
        {
            var r = await Check("SELECT s.publisher_id, SUM(s.height_cm) AS total FROM superhero s JOIN hero_power hp ON s.id = hp.hero_id GROUP BY s.publisher_id ORDER BY total DESC", new Warehouse());
            r.Status.Should().Be("differs");
            r.Reason.Should().Contain("repeats");
        }

        [Fact]
        public async Task Many_to_one_join_to_a_lookup_table_does_not_fan_out()
        {
            var w = new Warehouse();
            var r = await Check("SELECT p.publisher_name, COUNT(*) AS heroes FROM superhero s JOIN publisher p ON s.publisher_id = p.id GROUP BY p.publisher_name", w);
            r.Status.Should().Be("checked");
            w.Asked.Should().NotContain(q => q.StartsWith("SELECT COUNT(*), COUNT(DISTINCT"));
        }

        [Fact]
        public async Task Parts_that_add_up_to_the_total_are_checked()
        {
            var r = await Check("SELECT s.publisher_id, COUNT(*) AS heroes FROM superhero s GROUP BY s.publisher_id ORDER BY heroes DESC", new Warehouse());
            r.Status.Should().Be("checked");
            r.Method.Should().Contain("Parts");
            r.Answer.Should().Be(r.Second);
        }

        [Fact]
        public async Task Plain_distinct_count_is_recounted_with_distinct()
        {
            var w = new Warehouse();
            await Check("SELECT COUNT(DISTINCT s.publisher_id) FROM superhero s", w);
            w.Asked.Should().Contain(q => q.Contains("COUNT(DISTINCT t.c)"));
            w.Asked.Should().NotContain(q => q.Contains("COUNT(t.c)"));
        }

        [Fact]
        public async Task Grouped_distinct_count_is_not_compared_to_the_ungrouped_distinct_total()
        {
            var w = new Warehouse();
            var r = await Check("SELECT s.publisher_id, COUNT(DISTINCT s.id) AS n FROM superhero s GROUP BY s.publisher_id", w);
            r.Status.Should().NotBe("differs");
            w.Asked.Should().NotContain(q => q.Contains("SUM(p.m)"));
        }

        [Fact]
        public async Task Parts_that_do_not_add_up_to_the_total_are_flagged()
        {
            var r = await Check("SELECT s.publisher_id, COUNT(*) AS heroes FROM superhero s GROUP BY s.publisher_id", new Warehouse { PartsExtra = 3 });
            r.Status.Should().Be("differs");
            r.Difference.Should().Be(3);
            r.Reason.Should().Contain("add up");
        }

        [Fact]
        public async Task A_plain_list_has_no_check_and_no_badge()
        {
            (await Check("SELECT s.superhero_name FROM superhero s", new Warehouse())).Status.Should().Be("none");
            (await Check("SELECT AVG(s.height_cm) FROM superhero s", new Warehouse())).Status.Should().Be("none");
            (await Check("WITH x AS (SELECT 1) SELECT COUNT(*) FROM x", new Warehouse())).Status.Should().Be("none");
            (await Check("not sql at all", new Warehouse())).Status.Should().Be("none");
        }

        // --- A13 / A15: never blocks, never claims what did not run ------------------------------------------------

        [Fact]
        public async Task A_check_that_takes_too_long_is_skipped_and_says_so()
        {
            var r = await Check("SELECT COUNT(*) FROM superhero s", new Warehouse { Delay = TimeSpan.FromSeconds(5) }, TimeSpan.FromMilliseconds(150));
            r.Status.Should().Be("skipped");
            r.Reason.Should().Be("Check skipped (took too long)");
        }

        [Fact]
        public async Task A_failing_second_query_never_gives_checked()
        {
            foreach (var sql in new[]
            {
                "SELECT COUNT(*) FROM superhero s",
                "SELECT COUNT(*) FROM superhero s JOIN hero_power hp ON s.id = hp.hero_id",
                "SELECT s.publisher_id, COUNT(*) AS heroes FROM superhero s GROUP BY s.publisher_id",
            })
            {
                var r = await Check(sql, new Warehouse { Fail = true });
                r.Status.Should().Be("unavailable", sql);
                r.Status.Should().NotBe("checked");
            }
        }

        [Fact]
        public async Task A_cancelled_request_throws_instead_of_pretending()
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var w = new Warehouse { Delay = TimeSpan.FromSeconds(1) };
            var act = () => AnswerCheck.RunAsync("SELECT COUNT(*) FROM superhero s", w.Query, Budget, cts.Token);
            await act.Should().ThrowAsync<OperationCanceledException>();
        }

        // --- shape ----------------------------------------------------------------------------------------------

        [Fact]
        public void Shape_reads_the_joins_and_the_clauses()
        {
            var s = SqlShape.Parse("SELECT p.publisher_name, SUM(s.height_cm) AS total FROM superhero s LEFT JOIN publisher p ON s.publisher_id = p.id WHERE s.height_cm > 0 AND p.publisher_name <> 'x' GROUP BY p.publisher_name ORDER BY total DESC LIMIT 5")!;
            s.BaseTable.Should().Be("superhero");
            s.BaseAlias.Should().Be("s");
            s.Joins.Should().ContainSingle().Which.Table.Should().Be("publisher");
            s.GroupBy.Should().Be("p.publisher_name");
            s.Limit.Should().Be("5");
            s.SelectItems.Should().HaveCount(2);
            SqlShape.Parse("SELECT a FROM (SELECT 1 AS a) x").Should().BeNull();
        }

        // --- assumption chips ---------------------------------------------------------------------------------------

        [Fact]
        public void Chips_show_period_filter_metric_and_grain()
        {
            var chips = AnswerAssumptions.Chips("SELECT p.publisher_name, SUM(s.weight_kg) AS total FROM superhero s JOIN publisher p ON s.publisher_id = p.id WHERE s.created_date >= '2026-07-01' AND s.alignment_id = 1 GROUP BY p.publisher_name ORDER BY total DESC LIMIT 5");
            chips.Select(c => c.Kind).Should().Equal("period", "filter", "metric", "grain");
            chips.First(c => c.Kind == "period").Value.Should().Be("s.created_date >= '2026-07-01'");
            var metric = chips.First(c => c.Kind == "metric");
            metric.Options.Select(o => o.Label).Should().Equal("Total of weight kg", "Number of rows");
            chips.First(c => c.Kind == "grain").Value.Should().Be("One row per publisher_name");
        }

        [Fact]
        public void Editing_a_chip_changes_only_that_condition_and_keeps_the_rest()
        {
            var sql = "SELECT p.publisher_name, SUM(s.weight_kg) AS total FROM superhero s JOIN publisher p ON s.publisher_id = p.id WHERE s.created_date >= '2026-07-01' AND s.alignment_id = 1 GROUP BY p.publisher_name ORDER BY total DESC LIMIT 5";
            var edited = AnswerAssumptions.ApplyChip(sql, "s.created_date >= '2026-07-01'", "s.created_date >= '2026-01-01'");
            edited.Should().Contain("WHERE s.created_date >= '2026-01-01' AND s.alignment_id = 1 GROUP BY p.publisher_name ORDER BY total DESC LIMIT 5");
            AnswerAssumptions.ApplyChip(sql, "s.alignment_id = 1", "")!.Should().Contain("WHERE s.created_date >= '2026-07-01' GROUP BY");
        }

        [Fact]
        public void A_chip_edit_that_could_run_more_than_one_condition_is_refused()
        {
            var sql = "SELECT COUNT(*) FROM superhero s WHERE s.alignment_id = 1";
            AnswerAssumptions.ApplyChip(sql, "s.alignment_id = 1", "1=1; DROP TABLE superhero").Should().BeNull();
            AnswerAssumptions.ApplyChip(sql, "s.alignment_id = 1", "1=1 -- x").Should().BeNull();
            AnswerAssumptions.ApplyChip(sql, "something else", "s.alignment_id = 2").Should().BeNull();
        }

        // --- readings: ask only when they really differ ---------------------------------------------------------------

        private const string Ranking = "SELECT p.publisher_name, SUM(s.weight_kg) AS total FROM superhero s JOIN publisher p ON s.publisher_id = p.id GROUP BY p.publisher_name ORDER BY total DESC LIMIT 5";

        private static RowQuery Leaders(string byWeight, string byCount) => (sql, _) =>
            Task.FromResult<string?[]?>(sql.Contains("COUNT(*)") ? new[] { byCount, "40" } : new[] { byWeight, "9000" });

        [Fact]
        public async Task Two_readings_with_different_leaders_ask()
        {
            var r = await AnswerAssumptions.ReadingsAsync(Ranking, Leaders("Marvel Comics", "DC Comics"), Budget);
            r!.Ask.Should().BeTrue();
            r.Readings.Select(x => x.Leader).Should().Equal("Marvel Comics", "DC Comics");
            r.Readings.Select(x => x.Label).Should().Equal("Total of weight kg", "Number of rows");
            r.Readings.Single(x => x.Current).Sql.Should().Be(Ranking);
            r.Readings.Last().Sql.Should().Contain("COUNT(*) AS total").And.Contain("ORDER BY total DESC LIMIT 5");
            r.Term.Should().Be("rank:publisher_name");
        }

        [Fact]
        public async Task A_generated_ranking_with_schema_qualified_tables_and_a_tie_break_asks()
        {
            const string sql = "SELECT p.publisher_name, SUM(s.weight_kg) AS total_weight_kg FROM `superhero`.`superhero` s JOIN `superhero`.`publisher` p ON s.publisher_id = p.id GROUP BY p.id, p.publisher_name ORDER BY total_weight_kg DESC, p.id ASC LIMIT 5";
            var asked = new List<string>();
            var r = await AnswerAssumptions.ReadingsAsync(sql, (q, _) => { asked.Add(q); return Task.FromResult<string?[]?>(q.Contains("COUNT(*)") ? new[] { "Marvel Comics", "388" } : new[] { "", "99000083" }); }, Budget);
            r.Should().NotBeNull();
            r!.Ask.Should().BeTrue();
            asked.Should().OnlyContain(q => q.EndsWith("LIMIT 1"));
            asked.Last().Should().Contain("COUNT(*) AS total_weight_kg").And.Contain("ORDER BY total_weight_kg DESC, p.id ASC");
        }

        [Fact]
        public async Task A_ranking_ordered_by_the_spelled_out_aggregate_follows_the_other_reading()
        {
            const string sql = "SELECT p.publisher_name, SUM(s.weight_kg) AS total_weight_kg FROM superhero.superhero s JOIN superhero.publisher p ON s.publisher_id = p.id GROUP BY p.id, p.publisher_name ORDER BY SUM(s.weight_kg) DESC, p.id ASC LIMIT 5";
            var asked = new List<string>();
            var r = await AnswerAssumptions.ReadingsAsync(sql, (q, _) => { asked.Add(q); return Task.FromResult<string?[]?>(new[] { "x", "1" }); }, Budget);
            r.Should().NotBeNull();
            asked.Last().Should().Contain("COUNT(*) AS total_weight_kg").And.Contain("ORDER BY total_weight_kg DESC, p.id ASC").And.NotContain("SUM(");
        }

        [Fact]
        public async Task Readings_with_the_same_leader_do_not_ask()
        {
            var r = await AnswerAssumptions.ReadingsAsync(Ranking, Leaders("Marvel Comics", "marvel comics"), Budget);
            r!.Ask.Should().BeFalse();
        }

        [Fact]
        public async Task A_question_with_one_sensible_reading_has_no_readings()
        {
            var never = new RowQuery((_, _) => throw new InvalidOperationException("must not probe"));
            (await AnswerAssumptions.ReadingsAsync("SELECT COUNT(*) FROM superhero s", never, Budget)).Should().BeNull();
            (await AnswerAssumptions.ReadingsAsync("SELECT s.superhero_name FROM superhero s ORDER BY s.height_cm DESC LIMIT 5", never, Budget)).Should().BeNull();
        }

        [Fact]
        public async Task A_failed_probe_never_causes_a_question()
        {
            var r = await AnswerAssumptions.ReadingsAsync(Ranking, (_, _) => Task.FromResult<string?[]?>(null), Budget);
            r!.Ask.Should().BeFalse();
        }

        [Fact]
        public async Task Probing_too_slow_asks_nothing()
        {
            RowQuery slow = async (_, ct) => { await Task.Delay(5000, ct); return new[] { "x", "1" }; };
            (await AnswerAssumptions.ReadingsAsync(Ranking, slow, TimeSpan.FromMilliseconds(100))).Should().BeNull();
        }

        [Fact]
        public async Task A_count_of_joined_rows_has_a_distinct_reading()
        {
            var r = await AnswerAssumptions.ReadingsAsync(
                "SELECT s.publisher_id, COUNT(*) AS n FROM superhero s JOIN hero_power hp ON s.id = hp.hero_id GROUP BY s.publisher_id ORDER BY n DESC LIMIT 3",
                (sql, _) => Task.FromResult<string?[]?>(sql.Contains("DISTINCT") ? new[] { "2", "4" } : new[] { "1", "8" }), Budget);
            r!.Ask.Should().BeTrue();
            r.Readings.Last().Label.Should().Be("Distinct superhero");
        }
    }
}
