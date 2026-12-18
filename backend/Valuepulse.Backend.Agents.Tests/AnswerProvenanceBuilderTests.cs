using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;

namespace Valuepulse.Backend.Agents.Tests
{
    public class AnswerProvenanceBuilderTests
    {
        private const string CancelledSql = "SELECT COUNT(*) AS cancelled_flights FROM flights f WHERE f.year = 2025 AND f.cancelled = 1";

        private static AnswerProvenanceDto Build(string? sql, IEnumerable<string>? tables = null, IEnumerable<ProvenanceMetricDto>? metrics = null,
            long? rows = 1, double? value = null, IEnumerable<string>? hidden = null) =>
            AnswerProvenanceBuilder.Build(sql, "US Airline Operations 360", tables ?? new[] { "flights" }, metrics ?? Array.Empty<ProvenanceMetricDto>(), rows, value, hidden);

        [Fact]
        public void Lists_the_where_conditions_of_the_sql()
        {
            var p = Build(CancelledSql, value: 4821);
            p.Filters.Should().Equal("year = 2025", "cancelled = 1");
            p.FiltersKnown.Should().BeTrue();
            p.Tables.Should().Equal("flights");
            p.Product.Should().Be("US Airline Operations 360");
            p.Sql.Should().Be(CancelledSql);
        }

        [Fact]
        public void No_where_means_no_filter_and_it_is_known()
        {
            var p = Build("SELECT COUNT(*) FROM flights");
            p.Filters.Should().BeEmpty();
            p.FiltersKnown.Should().BeTrue();
        }

        [Fact]
        public void A_where_only_inside_a_subquery_is_not_guessed()
        {
            var p = Build("WITH c AS (SELECT * FROM flights WHERE year = 2025) SELECT COUNT(*) FROM c");
            p.Filters.Should().BeEmpty();
            p.FiltersKnown.Should().BeFalse();
        }

        [Fact]
        public void A_value_in_quotes_is_shown_as_written_not_stripped_of_its_dots()
        {
            var p = Build("SELECT COUNT(*) FROM users u WHERE u.email LIKE '%acme.com' AND u.region = 'eu.west'");
            p.Filters.Should().Equal("email LIKE '%acme.com'", "region = 'eu.west'");
        }

        [Fact]
        public void A_where_in_a_cte_next_to_an_outer_where_makes_the_list_incomplete()
        {
            var p = Build("WITH c AS (SELECT * FROM flights WHERE year = 2025) SELECT COUNT(*) FROM c WHERE cancelled = 1");
            p.Filters.Should().Equal("cancelled = 1");
            p.FiltersKnown.Should().BeFalse();
        }

        [Fact]
        public void Measure_columns_are_the_numeric_ones_that_are_not_ids_or_years()
        {
            var rows = new List<List<object?>>
            {
                new() { "Chicago", "ORD", 2025, 165, "1,200.5" },
                new() { "Denver", "DEN", 2025, 155, "900" },
            };
            var (columns, values) = AnswerProvenanceBuilder.MeasuresOf(new[] { "airport_name", "airport_code", "year", "cancelled_flights", "revenue" }, rows);
            columns.Should().Equal("cancelled_flights", "revenue");
            values.Should().Equal(165, 155, 1200.5, 900);
        }

        [Fact]
        public void Every_measure_cell_keeps_its_column_and_row_and_hidden_columns_are_left_out()
        {
            var rows = Enumerable.Range(1, 450).Select(i => new List<object?> { $"airport {i}", "secret", 1000 + i, i == 2 ? null : (object)i }).ToList();
            var columns = AnswerProvenanceBuilder.CellsOf(new[] { "airport_name", "crew_name", "cancelled_flights", "cancel_rate" }, rows, new[] { "crew_name" });
            columns.Select(c => (c.Column, c.Format)).Should().Equal(("cancelled_flights", "number"), ("cancel_rate", "percent100"));
            columns[0].Values.Should().HaveCount(450);
            columns[0].Values[420].Should().Be(1421);
            columns[1].Values[1].Should().BeNull();
            // no other value of a row (the airport, the hidden crew name) goes into the payload
            System.Text.Json.JsonSerializer.Serialize(columns).Should().NotContain("airport 421").And.NotContain("secret");
        }

        [Fact]
        public void A_column_with_a_text_cell_is_not_a_measure()
        {
            var rows = new List<List<object?>> { new() { 1, "n/a" }, new() { 2, "3" } };
            AnswerProvenanceBuilder.MeasuresOf(new[] { "total", "mixed" }, rows).Columns.Should().Equal("total");
        }

        [Fact]
        public void A_single_outer_where_is_complete()
        {
            Build(CancelledSql).FiltersKnown.Should().BeTrue();
        }

        [Fact]
        public void Between_is_one_condition_and_group_by_ends_the_clause()
        {
            var p = Build("SELECT carrier, COUNT(*) FROM flights WHERE day BETWEEN 1 AND 7 AND carrier = 'A AND B' GROUP BY carrier");
            p.Filters.Should().Equal("day BETWEEN 1 AND 7", "carrier = 'A AND B'");
        }

        [Fact]
        public void Row_count_of_a_single_count_star_is_the_number_itself()
        {
            var p = Build(CancelledSql, rows: 1, value: 4821);
            p.RowCount.Should().Be(4821);
            p.RowCountLabel.Should().Be("rows aggregated");
        }

        private static AnswerProvenanceDto WithKeys(string sql, params string[] keys) =>
            AnswerProvenanceBuilder.Build(sql, "P", new[] { "flight" }, Array.Empty<ProvenanceMetricDto>(), 1, 3066, null, null, null, keys);

        [Fact]
        public void Row_count_of_a_distinct_count_of_the_primary_key_over_one_table_is_the_number_itself()
        {
            var sql = "SELECT COUNT(DISTINCT f.flight_id) AS n FROM `p`.`d`.`flight` f WHERE f.cancelled = 1";
            WithKeys(sql, "flight_id").RowCount.Should().Be(3066);
            WithKeys(sql, "flight_id").RowCountLabel.Should().Be("rows aggregated");
        }

        [Fact]
        public void Row_count_of_a_distinct_count_is_not_claimed_when_the_column_is_not_a_key_or_tables_are_joined()
        {
            WithKeys("SELECT COUNT(DISTINCT f.tail_number) FROM flight f", "flight_id").RowCount.Should().BeNull();
            WithKeys("SELECT COUNT(DISTINCT f.flight_id) FROM flight f JOIN airport a ON a.id = f.origin", "flight_id").RowCount.Should().BeNull();
            WithKeys("SELECT COUNT(f.tail_number) FROM flight f").RowCount.Should().BeNull();
        }

        [Fact]
        public void A_distinct_count_of_a_column_named_like_the_tables_id_says_what_it_counted_without_a_key_in_the_metadata()
        {
            // the metadata often has no primary-key flag: the number is then described as distinct values, not as rows
            var p = WithKeys("SELECT COUNT(DISTINCT flight_id) FROM `p`.`d`.`flight` WHERE cancelled = 1");
            p.RowCount.Should().Be(3066);
            p.RowCountLabel.Should().Be("distinct flight_id values");
        }

        [Fact]
        public void Row_count_is_not_guessed_for_a_sum_over_one_row()
        {
            var p = Build("SELECT SUM(revenue) FROM bookings WHERE year = 2025", rows: 1, value: 1000);
            p.RowCount.Should().BeNull();
        }

        [Fact]
        public void Row_count_of_a_multi_row_result_is_labelled_as_the_result()
        {
            var p = Build("SELECT carrier, COUNT(*) FROM flights GROUP BY carrier", rows: 12);
            p.RowCount.Should().Be(12);
            p.RowCountLabel.Should().Be("rows in the result");
        }

        [Fact]
        public void Certification_is_carried_as_given_and_absent_when_not_given()
        {
            var metrics = new[]
            {
                new ProvenanceMetricDto { Name = "Cancelled flights", Kind = "business", Certification = "Certified" },
                new ProvenanceMetricDto { Name = "Delay", Kind = "composed" },
            };
            var p = Build(CancelledSql, metrics: metrics);
            p.Metrics[0].Certification.Should().Be("Certified");
            p.Metrics[1].Certification.Should().BeNull();
        }

        [Fact]
        public void A_filter_on_a_hidden_column_is_not_listed_and_the_sql_is_withheld()
        {
            var p = Build("SELECT COUNT(*) FROM flights WHERE year = 2025 AND passenger_ssn = '123'", hidden: new[] { "passenger_ssn" });
            p.Filters.Should().BeEmpty();
            p.FiltersKnown.Should().BeFalse();
            p.Sql.Should().BeNull();
            p.Filters.Concat(p.Tables).Should().NotContain(x => x.Contains("passenger_ssn"));
        }

        [Fact]
        public void Hidden_columns_the_query_does_not_touch_change_nothing()
        {
            var p = Build(CancelledSql, hidden: new[] { "passenger_ssn" });
            p.Filters.Should().HaveCount(2);
            p.Sql.Should().NotBeNull();
        }

        [Fact]
        public void No_sql_gives_an_empty_unknown_provenance()
        {
            var p = Build(null, rows: null);
            p.Filters.Should().BeEmpty();
            p.FiltersKnown.Should().BeFalse();
            p.RowCount.Should().BeNull();
            p.Sql.Should().BeNull();
        }
    }
}
