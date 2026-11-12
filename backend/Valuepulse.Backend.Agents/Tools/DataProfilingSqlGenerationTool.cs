using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Pipeline;
using ValuePulse.Backend.Models.Graph.DTO;
using ValuePulse.Backend.Models.Graph.Semantic;

namespace Valuepulse.Backend.Agents.Tools
{
    public class DataProfilingSqlGenerationTool : ITool
    {
        public string Name => "data_profiling_sql_generation_tool";
        public string Description => "Generates SQL queries to sample data distribution (Top N values for dimensions, Min/Max for dates) for Databricks and Snowflake.";
        public string GetParametersSchema() => @"{ ""semantic_views"": ""(Optional) List of views. Uses Context if null."" }";

        public Task<object> ExecuteAsync(Dictionary<string, object> parameters, OrchestrationContext context)
        {
            var views = context.SemanticViews;
            if (views == null || !views.Any()) return Task.FromResult<object>(new List<SqlGenerationPayload>());

            var payloads = new List<SqlGenerationPayload>();

            foreach (var view in views)
            {
                // Generate one big query per table to minimize round trips
                var sql = BuildProfilingQuery(view);

                if (!string.IsNullOrWhiteSpace(sql))
                {
                    payloads.Add(new SqlGenerationPayload
                    {
                        // We use a prefix to distinguish these from chart queries
                        SuggestionTitle = $"__PROFILE__{view.Provenance.SourceTable}",
                        Sql = sql,
                        // Store TableId in the metric ID slot so we can map results back later
                        Metrics = new List<MetricInfo> { new MetricInfo { Id = view.TableId } }
                    });
                }
            }

            return Task.FromResult<object>(payloads);
        }

        // Inside DataProfilingSqlGenerationTool.cs

        private string BuildProfilingQuery(SemanticViewVertex view)
        {
            var sb = new StringBuilder();
            var table = view.Provenance.SourceTable;
            bool isFirst = true;
            int subQueryCount = 0;

            // 1. Profile Categorical Dimensions (Top 5)
            var dimensionsToProfile = view.Dimensions.Where(d => !d.IsTimeHierarchy).ToList();

            foreach (var dim in dimensionsToProfile)
            {
                
                // We assume that if Expression == Name, it's a direct column.
                // If Expression != Name (e.g., "CASE WHEN..."), we must use the expression in the query.

                string columnExpression = string.IsNullOrWhiteSpace(dim.Expression) ? dim.Name : dim.Expression;

                // Safety: If the expression is complex, we alias it for the GROUP BY to work cleanly
                // But for this specific "Top 5" query structure, we need to repeat the expression 
                // or use a CTE. Let's use the expression directly in the select list.

                if (!isFirst) sb.AppendLine("UNION ALL");

                sb.AppendLine($"SELECT * FROM (");
                sb.AppendLine($"  SELECT '{dim.Name}' as col_name, CAST({columnExpression} AS STRING) as sample_value, CAST(COUNT(1) AS STRING) as frequency");
                sb.AppendLine($"  FROM {table}");
                // Group by the expression itself (ordinal '2' refers to sample_value)
                sb.AppendLine($"  GROUP BY 1, 2");
                sb.AppendLine($"  ORDER BY COUNT(1) DESC");
                sb.AppendLine($"  LIMIT 5");
                sb.AppendLine($") AS q_{subQueryCount++}");

                isFirst = false;
            }

            // 2. Profile Time Dimensions (Min/Max)
            var timeDims = view.Dimensions.Where(d => d.IsTimeHierarchy).ToList();

            foreach (var timeDim in timeDims)
            {
                if (!isFirst) sb.AppendLine("UNION ALL");

                string columnExpression = string.IsNullOrWhiteSpace(timeDim.Expression) ? timeDim.Name : timeDim.Expression;

                sb.AppendLine($"SELECT * FROM (");
                sb.AppendLine($"  SELECT '{timeDim.Name}' as col_name, CAST(MIN({columnExpression}) AS STRING) as sample_value, CAST(MAX({columnExpression}) AS STRING) as frequency");
                sb.AppendLine($"  FROM {table}");
                sb.AppendLine($") AS q_{subQueryCount++}");

                isFirst = false;
            }

            if (isFirst) return null;

            return sb.ToString();
        }
    }
}