using System;
using System.Collections.Generic;
using FluentAssertions;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.AI;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;
using ValuePulse.Backend.Services;
using Xunit;

namespace ValuePulse.Backend.IntegrationTests
{
    /// <summary>The calculated-field check must see a dataset's real columns however the table was loaded.</summary>
    public class CalcCheckRealColumnsTests
    {
        private static TableEmbeddingDto ProfiledOnly(params string[] names)
        {
            var t = new TableEmbeddingDto();
            foreach (var n in names) t.ColumnsWithProfiles.Add(new ColumnWithProfileDto { Column = new ColumnVertex { Name = n } });
            return t;
        }

        // Runs the formula through the same column lookup the check uses; returns the error text, or null when it translates.
        private static string? Check(string formula, List<string> columns, Func<string, string?>? extra = null)
        {
            try
            {
                CalcFormula.Translate(formula, n => BoardFilteringService.MatchColumn(columns, n) ?? extra?.Invoke(n));
                return null;
            }
            catch (CalcFormula.FormulaException ex) { return ex.Message; }
        }

        [Fact] // A1, A8
        public void Columns_only_in_ColumnsWithProfiles_pass_the_check()
        {
            var cols = BoardFilteringService.TableColumnNames(ProfiledOnly("dep_delay", "origin"), new List<SemanticViewVertex>());
            cols.Should().BeEquivalentTo(new[] { "dep_delay", "origin" });
            Check("AVG([dep_delay])", cols).Should().BeNull();
        }

        [Fact] // A3
        public void Names_match_ignoring_case_and_punctuation()
        {
            var cols = new List<string> { "dep_delay" };
            Check("AVG([DEP_DELAY])", cols).Should().BeNull();
            Check("AVG([dep delay])", cols).Should().BeNull();
        }

        [Fact] // A4
        public void A_column_that_does_not_exist_still_fails()
        {
            var cols = BoardFilteringService.TableColumnNames(ProfiledOnly("dep_delay"), new List<SemanticViewVertex>());
            Check("AVG([no_such_column])", cols).Should().Contain("isn't a field of this dataset");
        }

        [Fact] // A5
        public void A_semantic_dimension_still_resolves()
        {
            var cols = new List<string> { "status" };
            Check("COUNT([status_group])", cols, n => n == "status_group" ? "(CASE WHEN status = 'x' THEN 1 END)" : null).Should().BeNull();
        }

        [Fact] // A7
        public void With_no_metadata_columns_the_semantic_view_supplies_them()
        {
            var view = new SemanticViewVertex
            {
                TableColumns = new() { new ValuePulse.Backend.Models.Graph.Semantic.Dimension { Name = "delay_minutes", DataType = "int" } },
            };
            var cols = BoardFilteringService.TableColumnNames(new TableEmbeddingDto(), new List<SemanticViewVertex> { view });
            cols.Should().Contain("delay_minutes");
            Check("AVG([delay_minutes])", cols).Should().BeNull();
        }

        [Fact] // A9: the catalog's field list is the same as before (metadata columns first, else the semantic view's, plain-column breakdowns included, de-duplicated)
        public void Catalog_column_list_is_unchanged()
        {
            var t = new TableEmbeddingDto();
            t.ColumnVertices.Add(new ColumnVertex { Name = "status", DataType = "string", Description = "d" });
            BoardFilteringService.CatalogColumns(t, new List<SemanticViewVertex>()).Should().Equal(("status", "string", (string?)null, (string?)"d"));

            var view = new SemanticViewVertex
            {
                TableColumns = new() { new ValuePulse.Backend.Models.Graph.Semantic.Dimension { Name = "delay_minutes", DataType = "int", Label = "Delay" } },
                Dimensions = new()
                {
                    new ValuePulse.Backend.Models.Graph.Semantic.Dimension { Name = "Delay_Minutes", DataType = "int" },
                    new ValuePulse.Backend.Models.Graph.Semantic.Dimension { Name = "band", Expression = "CASE WHEN x THEN 1 END" },
                    new ValuePulse.Backend.Models.Graph.Semantic.Dimension { Name = "origin", Expression = "origin", DataType = "string" },
                },
            };
            BoardFilteringService.CatalogColumns(new TableEmbeddingDto(), new List<SemanticViewVertex> { view }).Select(c => c.Name)
                .Should().Equal("delay_minutes", "origin");
        }

        [Fact] // when ColumnVertices is filled it stays the source, as before
        public void ColumnVertices_stay_the_first_source()
        {
            var t = ProfiledOnly("from_profile");
            t.ColumnVertices.Add(new ColumnVertex { Name = "from_vertices" });
            BoardFilteringService.TableColumnNames(t, new List<SemanticViewVertex>()).Should().Equal("from_vertices");
        }
    }
}
