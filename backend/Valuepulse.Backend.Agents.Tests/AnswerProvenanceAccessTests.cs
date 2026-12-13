using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.API.Hubs.Mapper;

namespace Valuepulse.Backend.Agents.Tests
{
    public class AnswerProvenanceAccessTests
    {
        private static AnswerProvenanceDto Build(string sql, IEnumerable<ProvenanceMetricDto>? metrics = null,
            IEnumerable<string>? hidden = null, IEnumerable<string>? hiddenTables = null) =>
            AnswerProvenanceBuilder.Build(sql, "Test product", new[] { "flights" }, metrics ?? Array.Empty<ProvenanceMetricDto>(), 1, null, hidden, null, hiddenTables);

        [Fact]
        public void A_formula_naming_a_restricted_column_is_withheld()
        {
            var metrics = new[] { new ProvenanceMetricDto { Name = "Payroll", Kind = "business", Formula = "SUM(salary)", Meaning = "Total salary paid" } };
            var p = Build("SELECT SUM(salary) FROM staff", metrics, hidden: new[] { "salary" });
            p.Metrics[0].Formula.Should().BeNull();
            p.Metrics[0].Meaning.Should().BeNull();
            p.Metrics[0].Name.Should().Be("Payroll");
        }

        [Fact]
        public void A_formula_on_visible_columns_is_kept_for_a_restricted_reader()
        {
            var metrics = new[] { new ProvenanceMetricDto { Name = "Cancelled", Kind = "business", Formula = "SUM(cancelled)", Meaning = "Cancelled flights" } };
            var p = Build("SELECT SUM(cancelled) FROM flights", metrics, hidden: new[] { "salary" });
            p.Metrics[0].Formula.Should().Be("SUM(cancelled)");
            p.Metrics[0].Meaning.Should().Be("Cancelled flights");
        }

        [Theory]
        [InlineData("SELECT * FROM flights WHERE year = 2025")]
        [InlineData("SELECT f.* FROM flights f")]
        [InlineData("WITH c AS (SELECT year FROM flights) SELECT COUNT(*) FROM c")]
        [InlineData("SELECT COUNT(*) FROM (SELECT year FROM flights) t")]
        public void Sql_that_could_read_a_restricted_column_without_naming_it_is_withheld(string sql)
        {
            Build(sql, hidden: new[] { "salary" }).Sql.Should().BeNull();
        }

        [Fact]
        public void Sql_naming_an_owner_only_table_is_withheld_with_its_filters()
        {
            var p = Build("SELECT COUNT(*) FROM payroll WHERE year = 2025", hiddenTables: new[] { "payroll" });
            p.Sql.Should().BeNull();
            p.Filters.Should().BeEmpty();
            p.FiltersKnown.Should().BeFalse();
        }

        [Fact]
        public void A_formula_over_an_owner_only_table_is_withheld_even_when_its_column_is_not_classified()
        {
            var metrics = new[] { new ProvenanceMetricDto { Name = "SUM(base_pay)", Kind = "composed", Formula = "SUM(base_pay)", Meaning = "Total base_pay" } };
            var m = Build("SELECT SUM(base_pay) AS total FROM payroll", metrics, hiddenTables: new[] { "payroll" }).Metrics[0];
            m.Name.Should().BeEmpty();
            m.Formula.Should().BeNull();
            m.Meaning.Should().BeNull();
        }

        [Fact]
        public void A_formula_naming_an_owner_only_table_is_withheld()
        {
            var metrics = new[] { new ProvenanceMetricDto { Name = "Payroll", Kind = "business", Formula = "SUM(payroll.amount)" } };
            Build("SELECT 1 FROM flights", metrics, hiddenTables: new[] { "payroll" }).Metrics[0].Formula.Should().BeNull();
        }
    }
}
