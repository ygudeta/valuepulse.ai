using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Models.API.BI;
using ValuePulse.Backend.Models.API.Explorer;

namespace Valuepulse.Backend.Agents.Tests;

public class ViewBuilderHelperChartMetricsTests
{
    [Fact]
    public void BuildComponent_resolves_Y_when_axis_mapping_uses_logical_metric_name_but_column_is_sql_alias()
    {
        var ctx = new ExecutedQueryContext
        {
            Metrics = new List<MetricInfo>
            {
                new()
                {
                    Id = "m1",
                    Name = "revenue",
                    SqlAlias = "total_rev",
                    SourceTableId = "t1"
                }
            },
            Dimensions = new List<DimensionInfo>
            {
                new()
                {
                    Id = "d1",
                    Name = "month_label",
                    SqlAlias = "month_label",
                    SourceTableId = "t1"
                }
            },
            Directive = new VisualDirective
            {
                ChartType = "bar",
                AxisMapping = new AxisMapping
                {
                    XAxisColumn = "month_label",
                    YAxisColumns = new List<string> { "revenue" }
                }
            },
            QueryResult = new QueryModel
            {
                Success = true,
                Title = "Test",
                Output = new OutputModel
                {
                    Columns = new ColumnDataModel
                    {
                        Data = new List<ColumnInfo>
                        {
                            new() { Name = "month_label", Kind = "Dimension", Type = "string" },
                            new() { Name = "total_rev", Kind = "Metric", Type = "double" }
                        }
                    },
                    Rows = new RowDataModel
                    {
                        Data = new List<List<object>>
                        {
                            new() { "Jan", 100.0 },
                            new() { "Feb", 200.0 }
                        }
                    }
                }
            }
        };

        var component = ViewBuilderHelper.BuildComponent(ctx);

        component.ChartMetrics.Should().NotBeNull();
        component.ChartMetrics!.Y.Should().NotBeNull();
        component.ChartMetrics.Y.Should().ContainSingle(s => s.Name == "total_rev");
        component.ChartMetrics.X.Should().ContainSingle(s => s.Name == "month_label");
    }

    [Fact]
    public void BuildComponent_backfills_Y_when_mapping_has_only_X_and_numeric_columns_exist()
    {
        var ctx = new ExecutedQueryContext
        {
            Directive = new VisualDirective
            {
                ChartType = "line",
                AxisMapping = new AxisMapping
                {
                    XAxisColumn = "qtr",
                    YAxisColumns = new List<string>()
                }
            },
            QueryResult = new QueryModel
            {
                Success = true,
                Title = "Test",
                Output = new OutputModel
                {
                    Columns = new ColumnDataModel
                    {
                        Data = new List<ColumnInfo>
                        {
                            new() { Name = "qtr", Kind = "Time", Type = "date" },
                            new() { Name = "amount", Kind = "Dimension", Type = "string" },
                            new() { Name = "sales", Kind = "Metric", Type = "double" }
                        }
                    },
                    Rows = new RowDataModel
                    {
                        Data = new List<List<object>>
                        {
                            new() { "2024-01-01", "A", 10.0 },
                            new() { "2024-04-01", "B", 20.0 }
                        }
                    }
                }
            }
        };

        var component = ViewBuilderHelper.BuildComponent(ctx);

        component.ChartMetrics!.Y.Should().NotBeEmpty();
        component.ChartMetrics.Y.Should().Contain(s => s.Name == "sales");
    }
}
