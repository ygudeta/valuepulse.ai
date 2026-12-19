using Valuepulse.Backend.Agents.Tools.Helpers;

namespace Valuepulse.Backend.Agents.Tests;

public class WidgetDrillSqlTests
{
    private const string Chart = "SELECT region AS Region, SUM(revenue) AS Revenue FROM sales s JOIN stores st ON st.id = s.store_id WHERE s.year = 2024 GROUP BY region ORDER BY 2 DESC LIMIT 10";

    // the board builder's pipeline: cleaning rows, an aggregation stage, a final SELECT over it
    private const string Pipeline =
        "WITH cte_cleaning AS (SELECT j_constructors.name AS constructors_name, formula_1.public.results.points AS points FROM formula_1.public.results LEFT JOIN formula_1.public.constructors AS j_constructors ON formula_1.public.results.constructorid = j_constructors.constructorid LEFT JOIN formula_1.public.races ON formula_1.public.results.raceid = formula_1.public.races.raceid WHERE 1=1 AND (0 = 0 OR \"formula_1\".\"public\".\"races\".\"year\" IN (NULL))), " +
        "cte_aggregation AS (SELECT constructors_name, SUM(points) AS championship_points FROM cte_cleaning GROUP BY constructors_name) " +
        "SELECT constructors_name, championship_points FROM cte_aggregation ORDER BY championship_points DESC LIMIT 25";

    private const string Kpi =
        "WITH cte_cleaning AS (SELECT r.\"points\" AS \"points\" FROM \"formula_1\".\"public\".\"results\" AS r), cte_aggregation AS (SELECT SUM(c.\"points\") AS championship_points FROM cte_cleaning AS c) SELECT a.championship_points FROM cte_aggregation AS a";

    private static string? Expr(string c) => c switch { "Region" => "region", "City" => "\"City\"", _ => null };

    [Fact]
    public void Parse_splits_the_widget_query()
    {
        var p = WidgetDrillSql.Parse(Chart)!;
        Assert.NotNull(p);
        Assert.Equal("FROM sales s JOIN stores st ON st.id = s.store_id", p.From);
        Assert.Equal("s.year = 2024", p.Where);
        Assert.Equal(new[] { "Region" }, p.Dimensions.Select(d => d.Alias));
        Assert.Equal(new[] { "Revenue" }, p.Measures.Select(d => d.Alias));
        Assert.Equal("SUM(revenue)", p.FirstMeasureExpr());
        Assert.Null(p.SourceCte);
    }

    [Fact]
    public void Parse_keeps_a_with_prefix_and_ignores_keywords_inside_parentheses()
    {
        var p = WidgetDrillSql.Parse("WITH x AS (SELECT a, b FROM t WHERE c > 1) SELECT EXTRACT(YEAR FROM d) AS y, COUNT(*) AS n FROM x GROUP BY 1")!;
        Assert.StartsWith("WITH x AS (SELECT a, b FROM t WHERE c > 1) ", p.With);
        Assert.Equal("FROM x", p.From);
        Assert.Equal("", p.Where);
        Assert.Equal("EXTRACT(YEAR FROM d)", p.Dimensions.Single().Expr);
    }

    [Fact]
    public void A_pipeline_is_read_as_its_aggregation_stage_over_the_cleaning_rows()
    {
        var p = WidgetDrillSql.Parse(Pipeline)!;
        Assert.NotNull(p);
        Assert.Equal("FROM cte_cleaning", p.From);
        Assert.Equal(new[] { "constructors_name" }, p.Dimensions.Select(d => d.Alias));
        Assert.Equal("SUM(points)", p.FirstMeasureExpr());
        Assert.Equal("cte_cleaning", p.SourceCte);
        Assert.Equal(new[] { "constructors_name", "points" }, p.RecordColumns);
        Assert.StartsWith("WITH cte_cleaning AS (SELECT j_constructors.name", p.With);
        Assert.DoesNotContain("cte_aggregation", p.With);
    }

    [Fact]
    public void A_kpi_pipeline_has_a_measure_and_no_dimension()
    {
        var p = WidgetDrillSql.Parse(Kpi)!;
        Assert.Empty(p.Dimensions);
        Assert.Equal("SUM(c.\"points\")", p.FirstMeasureExpr());
        var rows = p.Records(Array.Empty<DrillStep>(), c => null, "postgres");
        Assert.Equal("SELECT \"points\" FROM cte_cleaning AS c", rows.Select);
    }

    [Fact]
    public void Pipeline_records_are_the_cleaning_rows_with_the_path_as_filter()
    {
        var p = WidgetDrillSql.Parse(Pipeline)!;
        var q = p.Records(new[] { new DrillStep("constructors_name", "Ferrari") }, p.ExprOf, "postgres");
        Assert.Equal("SELECT \"constructors_name\", \"points\" FROM cte_cleaning WHERE CAST(constructors_name AS VARCHAR) = 'Ferrari'", q.Select);
        Assert.StartsWith("WITH cte_cleaning AS (", q.With);
    }

    [Fact]
    public void A_level_the_widget_does_not_show_is_added_to_the_cleaning_stage()
    {
        var p = WidgetDrillSql.Parse(Pipeline)!;
        Assert.Equal("formula_1.public.races", p.TableRef("races"));
        Assert.Equal("j_constructors", p.TableRef("constructors"));
        Assert.Null(p.TableRef("drivers"));
        var ext = p.Extend(new[] { ("round", "formula_1.public.races.\"round\"") }, "postgres")!;
        Assert.Contains(", formula_1.public.races.\"round\" AS \"round\" FROM formula_1.public.results", ext.With);
        Assert.Equal("\"round\"", ext.ExprOf("round"));
        var level = ext.Level("round", ext.ExprOf("round")!, new[] { new DrillStep("constructors_name", "Ferrari") }, ext.ExprOf, "postgres", 501);
        Assert.EndsWith("SELECT \"round\" AS \"round\", SUM(points) AS \"championship_points\" FROM cte_cleaning WHERE CAST(constructors_name AS VARCHAR) = 'Ferrari' GROUP BY \"round\" ORDER BY 2 DESC LIMIT 501", level);
        var records = ext.Records(new[] { new DrillStep("constructors_name", "Ferrari"), new DrillStep("round", "3") }, ext.ExprOf, "postgres");
        Assert.Equal("SELECT \"constructors_name\", \"points\", \"round\" FROM cte_cleaning WHERE CAST(constructors_name AS VARCHAR) = 'Ferrari' AND CAST(\"round\" AS VARCHAR) = '3'", records.Select);
    }

    [Theory]
    [InlineData("SELECT a FROM t UNION SELECT a FROM u")]
    [InlineData("SELECT a, SUM(b) FROM t GROUP BY a HAVING SUM(b) > 3")]
    [InlineData("SELECT DISTINCT a FROM t")]
    [InlineData("SELECT a, SUM(b) OVER (PARTITION BY a) AS s FROM t")]
    [InlineData("SELECT 1")]
    [InlineData("DELETE FROM t")]
    [InlineData("")]
    public void Parse_refuses_what_it_cannot_rebuild(string sql) => Assert.Null(WidgetDrillSql.Parse(sql));

    [Fact]
    public void Records_adds_the_path_as_quoted_text_comparisons()
    {
        var p = WidgetDrillSql.Parse(Chart)!;
        var sql = p.Records(new[] { new DrillStep("Region", "West"), new DrillStep("City", "O'Brien") }, Expr, "postgres");
        Assert.Equal("SELECT * FROM sales s JOIN stores st ON st.id = s.store_id WHERE (s.year = 2024) AND CAST(region AS VARCHAR) = 'West' AND CAST(\"City\" AS VARCHAR) = 'O''Brien'", sql.Sql);
    }

    [Fact]
    public void A_value_can_not_break_out_of_its_quotes()
    {
        var p = WidgetDrillSql.Parse(Chart)!;
        var sql = p.Records(new[] { new DrillStep("Region", "x' OR '1'='1") }, Expr, "postgres");
        Assert.Contains("= 'x'' OR ''1''=''1'", sql.Sql);
        Assert.Throws<ArgumentException>(() => p.Records(new[] { new DrillStep("Region", "a\\' OR 1=1 --") }, Expr, "mysql"));
    }

    [Fact]
    public void An_unknown_column_is_refused_not_guessed()
    {
        var p = WidgetDrillSql.Parse(Chart)!;
        Assert.Throws<ArgumentException>(() => p.Records(new[] { new DrillStep("password", "x") }, Expr, "postgres"));
    }

    [Fact]
    public void Level_groups_the_next_level_with_the_widgets_own_measures()
    {
        var p = WidgetDrillSql.Parse(Chart)!;
        var sql = p.Level("City", "\"City\"", new[] { new DrillStep("Region", "West") }, Expr, "postgres", 501);
        Assert.Equal("SELECT \"City\" AS \"City\", SUM(revenue) AS \"Revenue\" FROM sales s JOIN stores st ON st.id = s.store_id WHERE (s.year = 2024) AND CAST(region AS VARCHAR) = 'West' GROUP BY \"City\" ORDER BY 2 DESC LIMIT 501", sql);
    }

    [Fact]
    public void Tile_measure_is_grouped_by_the_clicked_level_and_records_measure_is_flat()
    {
        var p = WidgetDrillSql.Parse(Chart)!;
        var path = new[] { new DrillStep("Region", "West") };
        Assert.Equal("SELECT SUM(revenue) AS v FROM sales s JOIN stores st ON st.id = s.store_id WHERE (s.year = 2024) GROUP BY region HAVING CAST(region AS VARCHAR) = 'West'", p.TileMeasure(path, Expr, "postgres"));
        Assert.Equal("SELECT SUM(revenue) AS v FROM sales s JOIN stores st ON st.id = s.store_id WHERE (s.year = 2024) AND CAST(region AS VARCHAR) = 'West'", p.RecordsMeasure(path, Expr, "postgres"));
    }

    [Theory]
    [InlineData("postgres", "WITH w AS (SELECT 1) SELECT * FROM (q) r ORDER BY \"Revenue\" DESC, 1, 2 LIMIT 50 OFFSET 100")]
    [InlineData("mysql", "WITH w AS (SELECT 1) SELECT * FROM (q) r ORDER BY `Revenue` DESC, 1, 2 LIMIT 50 OFFSET 100")]
    [InlineData("tsql", "WITH w AS (SELECT 1) SELECT * FROM (q) r ORDER BY [Revenue] DESC, 1, 2 OFFSET 100 ROWS FETCH NEXT 50 ROWS ONLY")]
    public void Page_sorts_on_the_server_and_pages_in_the_dialects_form(string dialect, string expected) =>
        Assert.Equal(expected, WidgetDrillSql.Page(new DrillQuery("WITH w AS (SELECT 1) ", "q"), new[] { "Region", "Revenue" }, "Revenue", true, 100, 50, dialect));

    [Fact]
    public void Page_without_a_sort_orders_by_every_column_so_pages_never_overlap() =>
        Assert.Equal("SELECT * FROM (q) r ORDER BY 1, 2, 3 LIMIT 10 OFFSET 0", WidgetDrillSql.Page(new DrillQuery("", "q"), new[] { "a", "b", "c" }, null, false, 0, 10, "postgres"));

    [Fact]
    public void Same_allows_only_rounding_differences()
    {
        Assert.True(WidgetDrillSql.Same(1248, 1248.0000001));
        Assert.False(WidgetDrillSql.Same(1248, 1249));
    }
}
