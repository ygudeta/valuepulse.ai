using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Pipeline;
using Valuepulse.Backend.Agents.Tools;

namespace Valuepulse.Backend.Agents.Agents
{
    public class ExplorationAgent
    {
        private readonly ExplorationTool _explorationTool;
        private readonly ProfilingTool _profilingTool;
        private readonly DataRelationshipDiscoveryTool _relationshipTool;

        public ExplorationAgent(ExplorationTool explorationTool, ProfilingTool profilingTool, DataRelationshipDiscoveryTool relationshipTool)
        {
            _explorationTool = explorationTool;
            _profilingTool = profilingTool;
            _relationshipTool = relationshipTool;
        }

        public async Task<OrchestrationResult> ExecuteAsync(OrchestrationContext context)
        {
            var message = context.Message?.ToLowerInvariant()?.Trim() ?? "";

            var (route, tableName) = ClassifyIntent(message, context);

            var parameters = new Dictionary<string, object> { { "user_request", context.Message } };
            if (!string.IsNullOrEmpty(tableName))
                parameters["table_name"] = tableName;

            object result;
            switch (route)
            {
                case ExplorationRoute.Profile:
                    result = await _profilingTool.ExecuteAsync(parameters, context);
                    break;
                case ExplorationRoute.Relationship:
                    result = await _relationshipTool.ExecuteAsync(parameters, context);
                    break;
                case ExplorationRoute.Sample:
                    result = await _explorationTool.ExecuteAsync(
                        new Dictionary<string, object>(parameters) { ["mode"] = "sample" }, context);
                    break;
                case ExplorationRoute.Describe:
                    result = await _explorationTool.ExecuteAsync(
                        new Dictionary<string, object>(parameters) { ["mode"] = "describe" }, context);
                    break;
                case ExplorationRoute.List:
                default:
                    result = await _explorationTool.ExecuteAsync(
                        new Dictionary<string, object>(parameters) { ["mode"] = "list" }, context);
                    break;
            }

            return new OrchestrationResult { Output = result, ShouldTerminate = true };
        }

        private (ExplorationRoute route, string tableName) ClassifyIntent(string message, OrchestrationContext context)
        {
            string matchedTable = ResolveTableName(message, context);

            if (Regex.IsMatch(message, @"\b(profile|profil|statistic|stats|analyze data|data quality|null|distinct count)\b"))
                return (ExplorationRoute.Profile, matchedTable);

            if (Regex.IsMatch(message, @"\b(relat|join|connect|foreign key|link between|how .* connect)\b"))
                return (ExplorationRoute.Relationship, matchedTable);

            if (Regex.IsMatch(message, @"\b(sample|preview|show (me )?data|first .* rows|example rows|peek|head)\b"))
                return (ExplorationRoute.Sample, matchedTable);

            if (Regex.IsMatch(message, @"\b(describe|detail|column|field|schema of|what.* in .* table|structure)\b"))
                return (ExplorationRoute.Describe, matchedTable);

            if (Regex.IsMatch(message, @"\b(list|show|table|what table|my data|what do i have|overview|explore)\b"))
                return (ExplorationRoute.List, null);

            return !string.IsNullOrEmpty(matchedTable)
                ? (ExplorationRoute.Describe, matchedTable)
                : (ExplorationRoute.List, null);
        }

        private string ResolveTableName(string message, OrchestrationContext context)
        {
            if (context.ScopedMetadata == null) return null;

            foreach (var table in context.ScopedMetadata)
            {
                var fullName = table.TableVertex.FullName?.ToLowerInvariant();
                var leafName = table.TableVertex.Name?.ToLowerInvariant();

                if (!string.IsNullOrEmpty(leafName) && message.Contains(leafName))
                    return table.TableVertex.FullName;
                if (!string.IsNullOrEmpty(fullName) && message.Contains(fullName))
                    return table.TableVertex.FullName;
            }
            return null;
        }

        private enum ExplorationRoute { List, Describe, Profile, Relationship, Sample }
    }
}
