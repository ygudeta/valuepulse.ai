using Valuepulse.Backend.Agents.Agents.Profile;
using Valuepulse.Backend.Agents.Agents.Sql;
using Valuepulse.Backend.Agents.Agents.Suggestion;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;
using ValuePulse.Backend.API.Hubs.Mapper;
using ValuePulse.Backend.Models.API.Threads;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Valuepulse.Backend.Agents.Tools.RootCauseAnalysisTool;
using System.Globalization;
using System.Text.Json.Serialization;

public class AgentResponseMapper : IAgentResponseMapper
{
    public List<FormatCompoundBaseDto> MapToResponseChunks(object agentResult)
    {
        if (agentResult == null)
            return new AgentResponseBuilder()
                .WithMarkdown("An unexpected error occurred.")
                .Build();

        switch (agentResult)
        {
            case DataVisualizationPayload dvp:
                return MapDataVisualizationPayload(dvp);

            case List<object> vizList when vizList.Any() && vizList.First().GetType().FullName.Contains("AnonymousType"):
                return MapVisualizationList(vizList);

            case RichAgentResult rar:
                return MapRichAgentResult(rar);

            case QueryResultWithLineage qrwl:
                return MapQueryResultWithLineage(qrwl);

            case DatabaseOverviewComponent doc:
                return MapDatabaseOverviewComponent(doc);

            case TableListComponent tlc:
                return MapTableListComponent(tlc);

            case TableSchemaComponent tsc:
                return MapTableSchemaComponent(tsc);

            case ExplorationSummaryComponent esc:
                return MapExplorationSummaryComponent(esc);

            case TableProfilingResult tpr:
                return MapTableProfilingResult(tpr);

            case ChatAgentResponse car:
                return MapChatAgentResponse(car);

            case ClarificationRequest cr:
                return MapClarificationRequest(cr);

            case List<AnomalyFinding> af:
                return MapAnomalyFindings(af);

            case ComparisonResult comp:
                return MapComparisonResult(comp);

            case List<DataQualityWarning> dqw:
                return MapDataQualityWarnings(dqw);

            case ForecastResult fr:
                return MapForecastResult(fr);

            case DecomposedPlan dp:
                return MapDecomposedPlan(dp);

            //case AnalysisFinding af:
            //    return MapAnalysisFinding(af);

            case GlossaryEntry ge:
                return MapGlossaryEntry(ge);

            case SqlGenerationResult sgr:
                return MapSqlGenerationResult(sgr);

            case string text:
                return new AgentResponseBuilder().WithMarkdown(text).Build();

            default:
                {

                    string jsonPayload;
                    try
                    {
                        var options = new JsonSerializerOptions
                        {
                            WriteIndented = true,
                            // This is crucial to prevent crashes on objects with circular references.
                            ReferenceHandler = ReferenceHandler.IgnoreCycles
                        };
                        jsonPayload = JsonSerializer.Serialize(agentResult, options);
                    }
                    catch (Exception ex)
                    {
                        jsonPayload = $"Could not serialize the object. Reason: {ex.Message}";
                    }

                    // Use a StringBuilder to efficiently construct the Markdown message.
                    var debugMessage = new StringBuilder();
                    debugMessage.AppendLine("**Unhandled Agent Result**");
                    debugMessage.AppendLine(); // Adds a blank line for spacing
                    debugMessage.AppendLine("I received a result that I don't know how to display. To add support, create a new `case` in the `AgentResponseMapper` for the following type:");
                    debugMessage.AppendLine();
                    debugMessage.AppendLine($"**Type:** `{agentResult.GetType().FullName}`");
                    debugMessage.AppendLine();
                    debugMessage.AppendLine("**Object Data:**");
                    debugMessage.AppendLine("```json");
                    debugMessage.AppendLine(jsonPayload);
                    debugMessage.AppendLine("```");

                    // Use the builder to create the final markdown component.
                    return new AgentResponseBuilder()
                        .WithMarkdown(debugMessage.ToString(), "Debug Information")
                        .Build();
                }
        }
    }

    // In AgentResponseMapper.cs

    // In AgentResponseMapper.cs

    private List<FormatCompoundBaseDto> MapRichAgentResult(RichAgentResult richResult)
    {
        var builder = new AgentResponseBuilder();

        // STEP 1: Add the Summary of the Main Content.
        // This is the descriptive text that should appear directly above the chart or table.
        if (!string.IsNullOrWhiteSpace(richResult.Summary))
        {
            builder.WithHtml(richResult.Summary); // No title needed, it's a direct summary.
        }

        // STEP 2: Recursively Map the Main Data Payload.
        // This calls the mapper to process the `DataVisualizationPayload` and create the tabs.
        if (richResult.MainOutput != null)
        {
            builder.AddChunks(MapToResponseChunks(richResult.MainOutput));
        }

        // STEP 3: Add the Suggestions, prioritizing the new complex format.
        // This section appears *after* the main content.

        // Case 1: The new 'ComplexSuggestions' list has items. Use the new builder method.
        if (richResult.ComplexSuggestions?.Any() == true)
        {
            // This will invoke the new `WithSuggestions(IEnumerable<FormatCompoundBaseDto>)` overload.
            builder.WithSuggestions(richResult.ComplexSuggestions);
        }
        // Case 2: Fallback to the legacy 'Suggestions' list if the complex one is empty.
        else if (richResult.Suggestions?.Any() == true)
        {
            // This will invoke the original `WithSuggestions(IEnumerable<SuggestedAction>)` overload.
            builder.WithSuggestions(richResult.Suggestions.Select(s => new SuggestedAction { DisplayText = s, Payload = s }));
        }

        return builder.Build();
    }


    /// <summary>
    /// Handles the composite payload containing both a query result and its lineage.
    /// It maps the query result first, then intelligently finds the created Tabs component
    /// and INJECTS the lineage view as a new tab.
    /// </summary>
    private List<FormatCompoundBaseDto> MapQueryResultWithLineage(QueryResultWithLineage payload)
    {
        // 1. First, map the original query result. This generates the list of components,
        //    including the FormatTabsDto that contains the Chart/Table/SQL views.
        var queryResultChunks = MapToResponseChunks(payload.QueryResult);

        // 2. If lineage data exists, we need to add it as a new tab (or a standalone chunk).
        if (payload.Repository != null)
        {
            var tabsDto = queryResultChunks.OfType<FormatTabsDto>().FirstOrDefault();

            if (tabsDto != null)
            {
                tabsDto.Data.Add(new FormatLineageDto
                {
                    Title = null,
                    Data = payload.Repository
                });

                if (tabsDto.Names == null)
                    tabsDto.Names = new List<string>();
                tabsDto.Names.Add("Lineage");
            }
            else
            {
                queryResultChunks.Add(new FormatLineageDto
                {
                    Title = null,
                    Data = payload.Repository
                });
            }
        }

        // 2b. How the answer was reached: product, assets read, ontology, definitions. Placed before Lineage.
        if (payload.AnswerContext != null)
        {
            var context = new FormatAnswerContextDto { Title = null, Data = payload.AnswerContext };
            var tabsDto = queryResultChunks.OfType<FormatTabsDto>().FirstOrDefault();
            if (tabsDto != null)
            {
                tabsDto.Names ??= new List<string>();
                var at = tabsDto.Names.IndexOf("Lineage");
                if (at < 0 || at > tabsDto.Data.Count) at = tabsDto.Data.Count;
                tabsDto.Data.Insert(Math.Min(at, tabsDto.Data.Count), context);
                tabsDto.Names.Insert(Math.Min(at, tabsDto.Names.Count), "Ontology");
            }
            else
            {
                queryResultChunks.Add(context);
            }
        }

        // 3. Data Quality tab only when the orchestrator supplied a quality aggregate (non-null).
        if (payload.QualityInsights != null)
        {
            var tabsDto = queryResultChunks.OfType<FormatTabsDto>().FirstOrDefault();

            if (tabsDto != null)
            {
                tabsDto.Data.Add(new FormatQualityDto
                {
                    Title = null,
                    Data = payload.QualityInsights
                });

                if (tabsDto.Names == null)
                    tabsDto.Names = new List<string>();
                tabsDto.Names.Add("Data Quality");
            }
            else
            {
                queryResultChunks.Add(new FormatQualityDto
                {
                    Title = null,
                    Data = payload.QualityInsights
                });
            }
        }

        return queryResultChunks;
    }



    private List<FormatCompoundBaseDto> MapDataVisualizationPayload(DataVisualizationPayload payload)
    {
        var builder = new AgentResponseBuilder();
        var tabContent = new List<FormatCompoundBaseDto>();
        var tabNames = new List<string>();

        // 1. Handle Visualization (Chart / Map / KPI) -- only when data shape supports it
        if (payload.ChartOptions != null && payload.IsChartable)
        {
            // Serialize the component (which is a ChartComponent) to inspect it dynamically
            var jsonString = JsonSerializer.Serialize(payload.ChartOptions);
            var componentNode = JsonNode.Parse(jsonString);

            // A. Resolve Visualization Type (Handle Pascal/camelCase)
            var vizType = !string.IsNullOrEmpty(payload.VisualizationType)
                ? payload.VisualizationType
                : (componentNode["type"] ?? componentNode["Type"])?.ToString();

            string lowerType = vizType?.ToLowerInvariant() ?? "table";

            // B. Resolve the Inner Component Title
            var componentTitle = componentNode["title"]?.ToString() ?? componentNode["Title"]?.ToString();

            // C. Universal Extractors (Handles "option" vs "Option" and "view" vs "View")
            var vizOptions = componentNode["option"] ?? componentNode["Option"];
            var chartView = componentNode["view"] ?? componentNode["View"] ?? payload.View; // <-- ADDED THIS EXTRACTOR

            string insight = componentNode?["insight"]?.ToString();

            switch (lowerType)
            {
                case "kpi":
                    var metricName = componentNode["chartMetrics"]?["single"]?
                                         .AsArray().FirstOrDefault()?["name"]?.ToString()
                                     ?? componentTitle
                                     ?? "Metric";

                    var displayName = !string.IsNullOrWhiteSpace(componentTitle) ? componentTitle : metricName;

                    var kpiDto = new FormatKpiDto
                    {
                        Title = null,
                        Data = new List<FormatKpiDto.KpiItemDto>
                    {
                        new FormatKpiDto.KpiItemDto
                        {
                            Name = displayName,
                            // a rate reads as a rate: 0.805 with format "percent" is "80.5%", never "0.8"
                            Value = KpiValue(vizOptions?["value"]?.ToString(), vizOptions?["format"]?.ToString()) ?? FormatCell(vizOptions?["value"]?.ToString()),
                            Note = insight,
                            Trend = vizOptions?["trend"]?.ToString(),
                            Compare = CompareOf(vizOptions),
                            Color = vizOptions?["color"]?.ToString(),
                            Symbol = vizOptions?["symbol"]?.ToString(),
                            Sign = vizOptions?["sign"]?.ToString()
                        }
                    }
                    };
                    tabContent.Add(kpiDto);
                    tabNames.Add("KPI");
                    break;

                case "map":
                    var rawStaticNode = vizOptions?["static"] ?? vizOptions?["Static"];
                    var layer = (vizOptions?["layer"] ?? vizOptions?["Layer"])?.ToString();
                    // a flow or region map may carry no points of its own
                    if (rawStaticNode is not JsonArray && layer is "flows" or "regions") rawStaticNode = new JsonArray();
                    if (rawStaticNode is JsonArray rawArray)
                    {
                        var markers = rawArray.Select(item => new MapMarkerDto
                        {
                            Id = item["id"]?.ToString() ?? Guid.NewGuid().ToString(),
                            Name = item["name"]?.ToString(),
                            Color = item["color"]?.ToString(),
                            Symbol = item["symbol"]?.ToString(),
                            LatLon = new[]
                            {
                            item["latlon"]?[0]?.ToString() ?? "0",
                            item["latlon"]?[1]?.ToString() ?? "0"
                        },
                            Extra = item["note"] != null
                                ? new List<string> { item["note"].ToString() }
                                : new List<string>(),
                            Scale = Number(item["scale"]),
                            Endpoint = item["endpoint"]?.GetValue<bool>() == true ? true : null,
                            M = item["m"] is JsonArray ms ? ms.Select(Number).ToArray() : null,
                        }).ToList();
                        var rawMeasures = (vizOptions?["measures"] ?? vizOptions?["Measures"]) as JsonArray;

                        var mapDto = new FormatMapDto
                        {
                            Title = null,
                            Data = new ViewMapDto
                            {
                                Static = markers,
                                Layer = layer,
                                Flows = (vizOptions?["flows"] ?? vizOptions?["Flows"])?.DeepClone(),
                                Regions = (vizOptions?["regions"] ?? vizOptions?["Regions"])?.DeepClone(),
                                RegionLevel = (vizOptions?["regionLevel"] ?? vizOptions?["RegionLevel"])?.ToString(),
                                Dimension = (vizOptions?["dimension"] ?? vizOptions?["Dimension"])?.ToString(),
                                Measures = rawMeasures?.Select(x => new MapMeasureDto
                                {
                                    Name = x?["name"]?.ToString() ?? "",
                                    Min = Number(x?["min"]) ?? 0,
                                    Max = Number(x?["max"]) ?? 0,
                                    MinLabel = x?["minLabel"]?.ToString(),
                                    MaxLabel = x?["maxLabel"]?.ToString(),
                                }).ToList(),
                            }
                        };

                        tabContent.Add(mapDto);
                        tabNames.Add("Map");
                    }
                    break;

                default:
                    // Standard ECharts (Bar, Line, Pie, etc.)
                    // Now we allow either Option or View to be present
                    if (vizOptions != null || chartView != null)
                    {
                        var chartDto = new FormatChartDto
                        {
                            Title = null,
                            Data = new FormatChartDto.ChartDataDto
                            {
                                Option = vizOptions,
                                View = chartView // <-- MAP THE VIEW HERE
                            }
                        };
                        tabContent.Add(chartDto);
                        tabNames.Add("Chart");
                    }
                    break;
            }
        }

        // 2. Handle Table data
        if (payload.TableData?.Rows?.Any() == true)
        {
            var tableDto = new FormatTableDto
            {
                Data = new FormatTableDto.ViewTableDto
                {
                    Columns = payload.TableData.Columns,
                    Rows = payload.TableData.Rows.Select(
                        row => row.Select(cell => FormatCell(cell)).ToList()
                    ).ToList()
                }
            };
            tabContent.Add(tableDto);
            tabNames.Add("Table");
        }

        // 3. Handle SQL
        if (!string.IsNullOrWhiteSpace(payload.ExecutedSql))
        {
            var sqlDto = new FormatSqlDto
            {
                Title = "",
                Data = SqlFormatterHelper.Format(payload.ExecutedSql)
            };
            tabContent.Add(sqlDto);
            tabNames.Add("SQL");
        }

        // 4. Build Tabs
        if (tabContent.Any())
        {
            builder.AddTabs(tabContent, tabNames, "");
        }

        var chunks = builder.Build();
        // the visual can be added to a PulseBI dashboard as a live widget
        if (payload.Widget != null && chunks.OfType<FormatTabsDto>().LastOrDefault() is { } tabs) tabs.Widget = payload.Widget;
        return chunks;
    }
    /// <summary>
    /// A centralized helper method to format any table cell value before it's sent to the frontend.
    /// This ensures numbers are rounded and dates are cleaned consistently.
    /// </summary>
    /// <param name="cell">The cell data object, which can be a number, date, or string.</param>
    /// <returns>A formatted string ready for display.</returns>
    /// <summary>The KPI option's comparison with the value's format, for the answer card's change line; null without one.</summary>
    public static object? CompareOf(System.Text.Json.Nodes.JsonNode? option)
    {
        var node = option?["compare"] ?? option?["Compare"];
        if (node == null) return null;
        var c = node.Deserialize<Valuepulse.Backend.Agents.Agents.Dashboard.KpiComparison>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (c?.Current == null || c.Previous == null) return null;
        return new { current = c.Current, previous = c.Previous, days = c.Days, betterWhen = c.BetterWhen, asOf = c.AsOf, format = option?["format"]?.ToString() };
    }

    /// <summary>
    /// A KPI value by its detected format:"percent" (a 0..1 share) → "80.5%", "percent100" (0..100) → "80.5%".
    /// Null for other formats (the plain number formatting applies).
    /// </summary>
    public static string? KpiValue(string? value, string? format)
    {        if (string.IsNullOrWhiteSpace(value) || !double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) || double.IsNaN(v)) return null;
        return format switch
        {
            "percent" => (v * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%",
            "percent100" => v.ToString("0.#", CultureInfo.InvariantCulture) + "%",
            _ => null,
        };
    }

    private string FormatCell(object cell)
    {
        if (cell == null) return string.Empty;
        var cellString = cell.ToString();

        // Priority 1: Check for numbers.
        if (decimal.TryParse(cellString, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal decimalValue))
        {
            if (Math.Abs(decimalValue) > 0 && Math.Abs(decimalValue) < 0.01m)
            {
                return decimalValue.ToString("N4", CultureInfo.InvariantCulture);
            }
            // whole numbers have no decimals (249, not 249.00); below 10,000 no separator either, so years read 2001
            if (decimalValue == decimal.Truncate(decimalValue))
                return Math.Abs(decimalValue) < 10000 ? decimalValue.ToString("0", CultureInfo.InvariantCulture) : decimalValue.ToString("N0", CultureInfo.InvariantCulture);
            return decimalValue.ToString("N2", CultureInfo.InvariantCulture);
        }

        // Priority 2: Check for dates, either as a DateTime object or a parseable string.
        if (cell is DateTime dateTimeValue)
        {
            return dateTimeValue.ToString("yyyy-MM-dd");
        }
        // only a real date (a time of day such as 14:29:00 would parse as today's date)
        if (Valuepulse.Backend.Agents.Tools.Helpers.ViewBuilderHelper.LooksLikeDate(cellString)
            && DateTime.TryParse(cellString, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime parsedDate))
        {
            return parsedDate.ToString("yyyy-MM-dd");
        }

        // Fallback for any other type.
        return cellString;
    }



    //private List<FormatCompoundBaseDto> MapAnalysisFinding(AnalysisFinding finding)
    //{
    //    // Start the response with the summary markdown, as before.
    //    var builder = new AgentResponseBuilder().WithMarkdown(finding.Summary, "Root Cause Analysis");

    //    // Check if there is valid supporting data to display.
    //    if (finding.TopDriver?.SupportingData?.Success == true)
    //    {
    //        var data = finding.TopDriver.SupportingData;
    //        var tabContent = new List<FormatCompoundBaseDto>();
    //        var tabNames = new List<string>();

    //        // 1. Create and add the Table DTO for the first tab.
    //        var tableDto = new FormatTableDto
    //        {
    //            Data = new FormatTableDto.ViewTableDto
    //            {
    //                Columns = data.Output.Columns.Data.Select(c => c.Name).ToList(),
    //                Rows = data.Output.Rows.Data
    //                           .Select(row => row.Select(cell => FormatCell(cell)).ToList())
    //                           .ToList()
    //            }
    //        };
    //        tabContent.Add(tableDto);
    //        tabNames.Add("Supporting Data");

    //        // 2. Create and add the SQL DTO for the second tab.
    //        if (!string.IsNullOrWhiteSpace(data.ExecutedSql))
    //        {
    //            var sqlDto = new FormatSqlDto
    //            {
    //                Data = SqlFormatterHelper.Format(data.ExecutedSql)
    //            };
    //            tabContent.Add(sqlDto);
    //            tabNames.Add("SQL");
    //        }

    //        // 3. Add the complete Tabs component to the response builder.
    //        builder.AddTabs(tabContent, tabNames, "Investigation Details");
    //    }

    //    return builder.Build();
    //}

    private List<FormatCompoundBaseDto> MapVisualizationList(List<object> components)
    {
        var dtos = components.Select(component =>
        {
            var jsonString = JsonSerializer.Serialize(component);
            var jsonNode = JsonNode.Parse(jsonString);
            var type = jsonNode["type"]?.GetValue<string>();
            var title = jsonNode["title"]?.GetValue<string>();
            var executedSql = jsonNode["executedSql"]?.GetValue<string>();

            // Handle Table Data separately to populate ExecutedSql
            FormatTableDto.ViewTableDto tableData = null;
            if (type == "table")
            {
                tableData = JsonSerializer.Deserialize<FormatTableDto.ViewTableDto>(jsonString, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (tableData != null)
                {
                    // The Rows property in the TS definition expects strings (HTMLMarkup)
                    // Let's ensure we convert our object data to strings to match the contract.
                    tableData.Rows = JsonSerializer.Deserialize<List<List<object>>>(jsonNode["rows"].ToJsonString())
                        .Select(row => row.Select(cell => cell?.ToString() ?? string.Empty).ToList())
                        .ToList<List<string>>();

                    //tableData.ExecutedSql = executedSql;
                }
            }

            var kpiDisplayName = title ?? "Metric";

            return type switch
            {
                "kpi" => (FormatCompoundBaseDto)new FormatKpiDto
                {
                    Title = kpiDisplayName,
                    Data = new List<FormatKpiDto.KpiItemDto>
                    {
                        new FormatKpiDto.KpiItemDto
                        {
                            Name = kpiDisplayName,
                            Value = KpiValue(jsonNode["option"]?["value"]?.ToString(), jsonNode["option"]?["format"]?.ToString()) ?? jsonNode["option"]?["value"]?.ToString() ?? jsonNode["value"]?.ToString(),
                            Trend = jsonNode["option"]?["trend"]?.ToString(),
                            Compare = CompareOf(jsonNode["option"]),
                            Color = jsonNode["option"]?["color"]?.ToString(),
                            Symbol = jsonNode["option"]?["symbol"]?.ToString(),
                            Sign = jsonNode["option"]?["sign"]?.ToString()
                        }
                    }
                },
                "table" => new FormatTableDto
                {
                    Title = null,
                    Data = tableData
                },

                // Correctly construct the FormatChartDto using the new, strongly-typed model.
                "chart" => new FormatChartDto
                {
                    Title = null,
                    Data = new FormatChartDto.ChartDataDto
                    {
                        // The actual ECharts configuration goes into the 'Option' property.
                        Option = jsonNode["option"],

                        // Safely deserialize the 'action' property if it exists, matching the TS definition.
                        Action = jsonNode["action"]?.Deserialize<ResponseActionDto>()
                    }
                },

                _ => new FormatMarkdownDto { Data = $"Unsupported component type: {type}" }
            };
        }).ToList();

        if (dtos.Count > 1)
        {

            return new AgentResponseBuilder().AddChunks(new[] {
            new FormatDashboardDto { Title = "Dashboard", Data = dtos.Cast<object>().ToList() }
        }).Build();
        }
        return dtos;
    }

    private List<FormatCompoundBaseDto> MapChatAgentResponse(ChatAgentResponse chatResponse)
    {
        return new AgentResponseBuilder()
            .WithMarkdown(chatResponse.ResponseText)
            .WithSuggestions(chatResponse.Suggestions.Select(s => new SuggestedAction { DisplayText = s.DisplayText, Payload = s.Payload }))
            .Build();
    }

    private List<FormatCompoundBaseDto> MapClarificationRequest(ClarificationRequest clarification)
    {
        return new AgentResponseBuilder()
            .WithMarkdown(clarification.Question)
            .WithSuggestions(clarification.Suggestions.Select(s => new SuggestedAction { DisplayText = s, Payload = s }))
            .Build();
    }

    private List<FormatCompoundBaseDto> MapAnomalyFindings(List<AnomalyFinding> findings)
    {
        return new AgentResponseBuilder()
             .AddChunks(new[] {
                new FormatAnomalyFindingsDto
                {
                    Title = "Anomaly Findings",
                    Data = findings.Select(f => new FormatAnomalyFindingsDto.AnomalyFindingItem
                    {
                        DataPoint = f.DataPoint,
                        Value = f.Value,
                        Reason = f.Reason
                    }).ToList()
                }
             })
            .Build();
    }

    private List<FormatCompoundBaseDto> MapComparisonResult(ComparisonResult comparison)
    {
        return new AgentResponseBuilder()
            .WithMarkdown(comparison.Summary)
            .AddChunks(new[] {
                new FormatKpiComparisonDto
                {
                    Data = new FormatKpiComparisonDto.KpiComparisonData
                    {
                        CurrentValue = comparison.CurrentValue,
                        PreviousValue = comparison.PreviousValue,
                        PercentageChange = comparison.PercentageChange,
                        Summary = comparison.Summary
                    }
                }
            })
            .Build();
    }

    private List<FormatCompoundBaseDto> MapDataQualityWarnings(List<DataQualityWarning> warnings)
    {
        return new AgentResponseBuilder()
             .AddChunks(new[] {
                new FormatDataQualityWarningDto
                {
                    Title = "Data Quality Notice",
                    Data = warnings.Select(w => new FormatDataQualityWarningDto.DataQualityWarningItem
                    {
                        ColumnName = w.ColumnName,
                        Message = w.Message
                    }).ToList()
                }
             })
            .Build();
    }

    private List<FormatCompoundBaseDto> MapForecastResult(ForecastResult forecast)
    {
        return new AgentResponseBuilder()
            .AddChunks(new[] {
                new FormatForecastChartDto
                {
                    Title = "Forecast",
                    Data = new FormatForecastChartDto.ForecastChartData
                    {
                        HistoricalData = forecast.HistoricalData,
                        ForecastedData = forecast.ForecastedData
                    }
                }
            })
            .Build();
    }

    private List<FormatCompoundBaseDto> MapDecomposedPlan(DecomposedPlan plan)
    {
        var builder = new AgentResponseBuilder().WithMarkdown(plan.Summary);
        if (plan.Steps?.Any() == true)
        {
            builder.AddList(plan.Steps, step => step, "decimal", "Execution Plan");
        }
        return builder.Build();
    }

    private List<FormatCompoundBaseDto> MapGlossaryEntry(GlossaryEntry entry)
    {
        return new AgentResponseBuilder()
            .AddChunks(new[] {
                new FormatGlossaryEntryDto
                {
                    Data = new FormatGlossaryEntryDto.GlossaryEntryData
                    {
                        Term = entry.Term,
                        Type = entry.Type,
                        ParentTable = entry.ParentTable,
                        Definition = entry.Definition,
                        TechnicalDetails = entry.TechnicalDetails
                    }
                }
            })
            .Build();
    }

    private List<FormatCompoundBaseDto> MapTableProfilingResult(TableProfilingResult profile)
    {
        return new AgentResponseBuilder()
           .AddChunks(new[] {
                new FormatProfileSummaryDto { Title = $"Data Profile for {profile.TableName}", Data = profile }
           })
           .Build();
    }



    /// <summary>
    /// Transforms the DatabaseOverviewComponent into a markdown summary with suggestion buttons.
    /// </summary>
    private List<FormatCompoundBaseDto> MapDatabaseOverviewComponent(DatabaseOverviewComponent overview)
    {
        var summaryText = $"This database contains {overview.TableCount} tables.";

        // Create actionable suggestions from the sample table names
        var suggestions = overview.SampleTableNames
            .Select(name => new SuggestedAction { DisplayText = $"Describe the '{name}' table", Payload = $"Describe the {name} table" })
            .ToList();

        return new AgentResponseBuilder()
            .WithMarkdown(summaryText, overview.Title)
            .WithSuggestions(suggestions, "You could start by exploring one of these:")
            .Build();
    }

    /// <summary>
    /// Transforms the TableListComponent into a standard FormatTableDto.
    /// This fixes the issue of the frontend not knowing how to render the custom object.
    /// </summary>
    private List<FormatCompoundBaseDto> MapTableListComponent(TableListComponent tableList)
    {
        var columns = new List<string> { "Table Name", "Description", "Column Count" };

        var rows = tableList.Tables.Select(table => new List<object>
    {
        table.FriendlyName,
        table.Description,
        table.ColumnCount
    }).ToList();

        return new AgentResponseBuilder()
            .AddTable(columns, rows, tableList.Title)
            .Build();
    }

    /// <summary>
    /// Transforms the TableSchemaComponent into a standard FormatTableDto.
    /// This provides a clean, tabular view of a table's schema.
    /// </summary>
    private List<FormatCompoundBaseDto> MapTableSchemaComponent(TableSchemaComponent schema)
    {
        var columns = new List<string> { "Column Name", "Data Type", "Description" };

        var rows = schema.Columns.Select(col => new List<object>
    {
        col.FriendlyName, // Using FriendlyName for better readability
        col.DataType,
        col.Description
    }).ToList();

        return new AgentResponseBuilder()
            .WithMarkdown(schema.Description) // Use the table's description as a header
            .AddTable(columns, rows, $"Schema for {schema.FriendlyTableName}")
            .Build();
    }

    /// <summary>
    /// Transforms the simple ExplorationSummaryComponent into markdown text and suggestion buttons.
    /// </summary>
    private List<FormatCompoundBaseDto> MapExplorationSummaryComponent(ExplorationSummaryComponent summaryComponent)
    {
        // Convert the list of string suggestions into the required SuggestedAction objects
        var suggestions = summaryComponent.Suggestions
            .Select(s => new SuggestedAction { DisplayText = s, Payload = s })
            .ToList();

        return new AgentResponseBuilder()
            .WithMarkdown(summaryComponent.Summary)
            .WithSuggestions(suggestions)
            .Build();
    }

    /// <summary>
    /// Maps the intermediate SqlGenerationResult into a final UI component.
    /// This handler is crucial for execution paths that run a query directly without
    /// going through the full visualization and summarization pipeline. It defaults
    /// to showing a data table and the corresponding SQL.
    /// </summary>
    private List<FormatCompoundBaseDto> MapSqlGenerationResult(SqlGenerationResult result)
    {
        var builder = new AgentResponseBuilder();
        var queryResult = result?.QueryResult;

        // Handle cases where execution failed or returned no data.
        if (queryResult == null || queryResult.Success == false)
        {
            return builder.WithMarkdown(
                $"The query execution failed or returned an invalid result. \n\n**SQL:**\n```sql\n{result?.Sql}\n```\n**Error:**\n`{queryResult?.ErrorMessage}`",
                "Execution Error"
            ).Build();
        }

        // If there's no data, just show the SQL that was run.
        if (queryResult.Output?.Rows?.Data == null || !queryResult.Output.Rows.Data.Any())
        {
            return builder
                .WithMarkdown("The query ran successfully but returned no rows.", "Empty Result")
                .AddChunks(new[] { new FormatSqlDto { Title = "Executed SQL", Data = SqlFormatterHelper.Format(result.Sql) } })
                .Build();
        }

        // --- Build a Tabbed View: Table + SQL ---
        var tabContent = new List<FormatCompoundBaseDto>();
        var tabNames = new List<string>();

        // 1. Create the Table DTO for the "Table" tab
        var tableDto = new FormatTableDto
        {
            Data = new FormatTableDto.ViewTableDto
            {
                Columns = queryResult.Output.Columns.Data.Select(c => c.Name).ToList(),
                // Your ViewTableDto expects List<List<string>>, so we must convert all cell objects.
                Rows = queryResult.Output.Rows.Data
                    .Select(row => row.Select(cell => FormatCell(cell)).ToList())
                    .ToList(),

            }
        };
        tabContent.Add(tableDto);
        tabNames.Add("Table");

        // 2. Create the SQL DTO for the "SQL" tab
        var sqlDto = new FormatSqlDto
        {
            Data = SqlFormatterHelper.Format(result.Sql)
        };
        tabContent.Add(sqlDto);
        tabNames.Add("SQL");

        // 3. Add the complete Tabs component to the response
        builder.AddTabs(tabContent, tabNames, "");

        return builder.Build();
    }

    /// <summary>
    /// Maps the KpiGenerationResult to a summary and a set of clickable KPI cards.
    /// </summary>
    private List<FormatCompoundBaseDto> MapKpiGenerationResult(KpiGenerationResult result)
    {
        var builder = new AgentResponseBuilder();

        if (!string.IsNullOrWhiteSpace(result.Summary))
        {
            builder.WithMarkdown(result.Summary, "Dataset Overview");
        }

        if (result.Suggestions?.Any() == true)
        {
            builder.AddCards(
                result.Suggestions,
                suggestion => new FormatCardsDto.CardItem
                {
                    Html = $"<b>{suggestion.Title}</b><p style='font-size: 0.9em; margin-top: 4px;'>{suggestion.Description}</p>",
                    Action = new ResponseActionDto { Type = "followup", Prompt = suggestion.Payload }
                },
                "Suggested KPIs"
            );
        }
        return builder.Build();
    }

    /// <summary>
    /// Maps a list of WorkflowSuggestions to clickable cards.
    /// </summary>
    private List<FormatCompoundBaseDto> MapWorkflowSuggestions(List<WorkflowSuggestion> suggestions)
    {
        return new AgentResponseBuilder()
            .AddCards(
                suggestions,
                suggestion => new FormatCardsDto.CardItem
                {
                    Html = $"<b>{suggestion.Title}</b><p style='font-size: 0.9em; margin-top: 4px;'>{suggestion.Description}</p>",
                    Action = new ResponseActionDto { Type = "followup", Prompt = suggestion.Payload }
                },
                "Suggested Workflows"
            ).Build();
    }

    /// <summary>
    /// Maps a generic list of strings to suggestion buttons.
    /// </summary>
    private List<FormatCompoundBaseDto> MapStringListSuggestions(List<string> suggestions)
    {
        return new AgentResponseBuilder()
            .WithSuggestions(suggestions.Select(s => new SuggestedAction { DisplayText = s, Payload = s }), "Related Analyses")
            .Build();
    }

    /// <summary>A JSON number (or numeric string) as double; null when absent or not a number.</summary>
    private static double? Number(JsonNode? node)
    {
        if (node == null) return null;
        try { if (node is JsonValue v && v.TryGetValue<double>(out var d)) return d; } catch { }
        return double.TryParse(node.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : null;
    }
}
