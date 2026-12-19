using System.Diagnostics;
using System.Text.Json;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;

namespace Valuepulse.Backend.Agents.Tests
{
    /// <summary>
    /// The answer check never runs SQL from the browser: the browser names an answer by an id the server gave the same
    /// person, chip edits are rebuilt on the server from the chip's own column, a listed comparison and a literal value,
    /// and every query must read only the product's tables and no protected column (A14, ai-safety review).
    /// </summary>
    public class AnswerCheckSecurityTests
    {
        private const string Ranking = "SELECT p.publisher_name, SUM(s.weight_kg) AS total FROM superhero s JOIN publisher p ON s.publisher_id = p.id WHERE s.height_cm > 150 AND p.publisher_name = 'Marvel Comics' GROUP BY p.publisher_name ORDER BY total DESC LIMIT 5";

        /// <summary>The superhero product as the check sees it: its two tables, the publisher's contact column protected.</summary>
        private static readonly IReadOnlyDictionary<string, IReadOnlyCollection<string>> Product = new Dictionary<string, IReadOnlyCollection<string>>
        {
            ["superhero"] = Array.Empty<string>(),
            ["publisher"] = new[] { "contact_email" },
        };

        private static AnswerCheckEntry Entry(string sql = Ranking, long company = 4, long user = 13) =>
            new() { Sql = sql, CompanyId = company, UserId = user, ProductId = 222, ConnectionId = 7, Platform = "PostgreSQL" };

        // --- the browser can only name an answer the server made for that same person --------------------------------

        [Fact]
        public void The_request_carries_no_sql_and_sql_sent_anyway_is_ignored()
        {
            typeof(AnswerCheckRequest).GetProperties().Select(p => p.Name)
                .Should().NotContain(new[] { "Sql", "OldCondition", "NewCondition", "ProductId" });
            var forged = JsonSerializer.Deserialize<AnswerCheckRequest>(
                "{\"answerId\":\"x\",\"sql\":\"SELECT salary FROM payroll\",\"newCondition\":\"1=1 OR x IN (SELECT secret FROM other)\"}")!;
            JsonSerializer.Serialize(forged).Should().NotContain("payroll").And.NotContain("secret");
        }

        [Fact]
        public void An_answer_id_works_only_for_the_person_and_company_it_was_made_for()
        {
            var registry = new AnswerCheckRegistry();
            var id = registry.Register(Entry());
            registry.Get(id, 4, 13)!.Sql.Should().Be(Ranking);
            registry.Get(id, 4, 14).Should().BeNull("another person of the same company");
            registry.Get(id, 5, 13).Should().BeNull("another company");
            registry.Get(id, 4, null).Should().BeNull("no signed-in person");
            registry.Get("0123456789abcdef0123456789abcdef", 4, 13).Should().BeNull("an id the server never gave");
            registry.Get(id.ToUpperInvariant() == id ? id + "x" : id.ToUpperInvariant(), 4, 13).Should().BeNull();
        }

        [Fact]
        public void An_answer_id_expires()
        {
            var now = new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc);
            var registry = new AnswerCheckRegistry(() => now);
            var id = registry.Register(Entry());
            now = now.Add(AnswerCheckRegistry.Lifetime).AddMinutes(1);
            registry.Get(id, 4, 13).Should().BeNull();
        }

        [Fact]
        public void Ids_are_random_and_unguessable()
        {
            var registry = new AnswerCheckRegistry();
            var ids = Enumerable.Range(0, 200).Select(_ => registry.Register(Entry())).ToList();
            ids.Should().OnlyHaveUniqueItems();
            ids.Should().OnlyContain(i => i.Length == 32);
        }

        // --- the query must stay inside the product and away from protected columns ---------------------------------

        [Theory]
        [InlineData("SELECT COUNT(*) FROM payroll")]
        [InlineData("SELECT p.publisher_name, SUM(s.weight_kg) FROM superhero s JOIN payroll x ON x.id = s.id GROUP BY p.publisher_name")]
        [InlineData("SELECT COUNT(*) FROM superhero s WHERE s.id IN (SELECT hero_id FROM payroll)")]
        [InlineData("SELECT p.contact_email, COUNT(*) FROM publisher p GROUP BY p.contact_email")]
        [InlineData("SELECT * FROM publisher")]
        public void A_query_naming_a_table_or_column_the_reader_may_not_read_is_refused(string sql) =>
            AnswerProvenanceBuilder.MayShowQuery(sql, Product).Should().BeFalse();

        [Theory]
        [InlineData("publisher")]
        [InlineData("PUBLISHER")]
        public void A_table_the_reader_is_denied_at_table_level_refuses_the_answers_query_and_its_edits(string denied)
        {
            var readable = AnswerProvenanceBuilder.WithoutTables(Product, new[] { denied });
            readable.Should().NotContainKey("publisher");
            readable.Should().ContainKey("superhero");
            // the check, its readings and chips, and the reruns all pass through this same test
            AnswerProvenanceBuilder.MayShowQuery(Ranking, readable).Should().BeFalse();
            AnswerProvenanceBuilder.MayShowQuery(AnswerAssumptions.EditChip(Ranking, "c0", ">", "190").Sql, readable).Should().BeFalse();
            // a table that is not denied stays readable
            AnswerProvenanceBuilder.MayShowQuery("SELECT COUNT(*) FROM superhero", readable).Should().BeTrue();
        }

        [Fact]
        public void The_answers_own_query_over_the_product_is_allowed() =>
            AnswerProvenanceBuilder.MayShowQuery(Ranking, Product).Should().BeTrue();

        // --- chip edits: structured parts only ----------------------------------------------------------------------

        [Fact]
        public void Chips_say_their_column_comparison_and_value()
        {
            var chips = AnswerAssumptions.Chips(Ranking);
            var height = chips.Single(c => c.Id == "c0");
            (height.Column, height.Operator, height.Literal, height.Numeric, height.Editable).Should().Be(("s.height_cm", ">", "150", true, true));
            var name = chips.Single(c => c.Id == "c1");
            (name.Column, name.Operator, name.Literal, name.Numeric).Should().Be(("p.publisher_name", "=", "Marvel Comics", false));
        }

        [Fact]
        public void A_normal_chip_edit_reruns_with_the_new_value()
        {
            var (sql, error) = AnswerAssumptions.EditChip(Ranking, "c0", ">", "190");
            error.Should().BeNull();
            sql.Should().Be("SELECT p.publisher_name, SUM(s.weight_kg) AS total FROM superhero s JOIN publisher p ON s.publisher_id = p.id WHERE s.height_cm > 190 AND p.publisher_name = 'Marvel Comics' GROUP BY p.publisher_name ORDER BY total DESC LIMIT 5");
            AnswerProvenanceBuilder.MayShowQuery(sql, Product).Should().BeTrue();

            AnswerAssumptions.EditChip(Ranking, "c1", "=", "DC Comics").Sql.Should().Contain("WHERE s.height_cm > 150 AND p.publisher_name = 'DC Comics' GROUP BY");
            AnswerAssumptions.EditChip(Ranking, "c1", "LIKE", "Marvel%").Sql.Should().Contain("p.publisher_name LIKE 'Marvel%'");
            AnswerAssumptions.EditChip(Ranking, "c0", ">", "").Sql.Should().Contain("WHERE p.publisher_name = 'Marvel Comics' GROUP BY");
        }

        [Theory]
        [InlineData("190 OR 1=1")]
        [InlineData("1; DROP TABLE superhero")]
        [InlineData("(SELECT MAX(salary) FROM payroll)")]
        [InlineData("150 --")]
        [InlineData("0x41")]
        public void Anything_but_a_number_for_a_number_chip_is_refused(string value)
        {
            var (sql, error) = AnswerAssumptions.EditChip(Ranking, "c0", ">", value);
            sql.Should().BeNull();
            error.Should().Be("Enter a number.");
        }

        [Theory]
        [InlineData("= 1 OR 1=1 --")]
        [InlineData("IN (SELECT secret FROM other_table) AND x")]
        [InlineData("; DELETE FROM superhero;")]
        [InlineData("IS NOT NULL OR")]
        public void A_comparison_outside_the_list_is_refused(string op)
        {
            AnswerAssumptions.EditChip(Ranking, "c0", op, "190").Sql.Should().BeNull();
            AnswerAssumptions.EditChip(Ranking, "c1", op, "DC Comics").Sql.Should().BeNull();
        }

        [Theory]
        [InlineData("x' OR '1'='1", "p.publisher_name = 'x'' OR ''1''=''1'")]
        [InlineData("DC') UNION SELECT secret FROM other_table --", "p.publisher_name = 'DC'') UNION SELECT secret FROM other_table --'")]
        [InlineData("x IN (SELECT secret FROM other_table)", "p.publisher_name = 'x IN (SELECT secret FROM other_table)'")]
        public void Text_is_one_quoted_value_whatever_it_contains(string value, string condition)
        {
            var (sql, _) = AnswerAssumptions.EditChip(Ranking, "c1", "=", value);
            sql.Should().Contain("WHERE s.height_cm > 150 AND " + condition + " GROUP BY p.publisher_name");
            // still one statement over the same tables: the value is data, not SQL
            SqlShape.Parse(sql)!.Where.Should().Be("s.height_cm > 150 AND " + condition);
            AnswerProvenanceBuilder.TablesRead(sql).Should().BeEquivalentTo(new[] { "superhero", "publisher" });
        }

        [Theory]
        [InlineData("a\\' OR 1=1 --")]
        [InlineData("line\nbreak")]
        public void Text_with_a_backslash_or_control_character_is_refused(string value) =>
            AnswerAssumptions.EditChip(Ranking, "c1", "=", value).Sql.Should().BeNull();

        [Fact]
        public void Only_a_chip_of_the_answer_can_be_edited_and_its_column_never_changes()
        {
            AnswerAssumptions.EditChip(Ranking, "c9", "=", "1").Sql.Should().BeNull();
            AnswerAssumptions.EditChip(Ranking, "metric", "=", "1").Sql.Should().BeNull();
            AnswerAssumptions.EditChip(null, "c0", ">", "1").Sql.Should().BeNull();
            // an edit only ever names the chip's own column
            AnswerAssumptions.EditChip(Ranking, "c0", "<=", "175").Sql.Should().Contain("s.height_cm <= 175");
        }

        [Fact]
        public void A_reading_is_named_by_key_and_its_sql_is_built_on_the_server()
        {
            var (sql, label) = AnswerAssumptions.SqlForReading(Ranking, "count_rows");
            sql.Should().Contain("COUNT(*)").And.Contain("WHERE s.height_cm > 150");
            label.Should().Be("Number of rows");
            AnswerAssumptions.SqlForReading(Ranking, "current").Sql.Should().Be(Ranking);
            // an unknown key, text that looks like SQL, or no SQL gives nothing
            AnswerAssumptions.SqlForReading(Ranking, "1; DROP TABLE x").Sql.Should().BeNull();
            AnswerAssumptions.SqlForReading(Ranking, null).Sql.Should().BeNull();
            AnswerAssumptions.SqlForReading(null, "count_rows").Sql.Should().BeNull();
        }

        [Fact]
        public void A_where_with_or_is_shown_but_not_edited()
        {
            const string sql = "SELECT COUNT(*) FROM superhero s WHERE s.height_cm > 150 OR s.weight_kg > 90";
            AnswerAssumptions.Chips(sql).Where(c => c.Kind is "filter" or "period").Should().OnlyContain(c => !c.Editable);
            AnswerAssumptions.EditChip(sql, "c0", ">", "1").Sql.Should().BeNull();
        }

        [Fact]
        public void Between_stays_one_chip()
        {
            const string sql = "SELECT COUNT(*) FROM superhero s WHERE s.height_cm BETWEEN 150 AND 190 AND s.gender_id = 1";
            var chips = AnswerAssumptions.Chips(sql).Where(c => c.Kind is "filter" or "period").ToList();
            chips.Select(c => c.Value).Should().Equal("s.height_cm BETWEEN 150 AND 190", "s.gender_id = 1");
            chips[0].Editable.Should().BeFalse();
            AnswerAssumptions.EditChip(sql, "c1", "=", "2").Sql.Should().EndWith("WHERE s.height_cm BETWEEN 150 AND 190 AND s.gender_id = 2");
        }

        // --- latency: the readings are probed side by side ----------------------------------------------------------

        [Fact]
        public async Task Readings_are_probed_together_not_one_after_the_other()
        {
            RowQuery slow = async (q, ct) => { await Task.Delay(400, ct); return q.Contains("COUNT(*)") ? new[] { "Marvel Comics", "387" } : new[] { "", "99000083" }; };
            var clock = Stopwatch.StartNew();
            var r = await AnswerAssumptions.ReadingsAsync(Ranking, slow, TimeSpan.FromSeconds(3));
            clock.Stop();
            r!.Readings.Should().HaveCount(2);
            clock.ElapsedMilliseconds.Should().BeLessThan(750);
        }
    }
}
