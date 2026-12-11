using global::ValuePulse.Backend.Models.API.Repository.DataQuality;
using global::ValuePulse.Backend.Models.Graph.DataQuality;
using System.Text.Json;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.API.Repository.DataQuality;
using static ValuePulse.Backend.Connectors.AI.DQRuleSuggesterAgent;

namespace ValuePulse.Backend.API.Service
{
      
        public static class RuleMapper
        {
            public static QualityRule MapSuggestedRuleToQualityRule(SuggestedRule suggestedRule, List<RuleDefinition> ruleDefinitions)
            {
                var ruleDefinition = ruleDefinitions.FirstOrDefault(rd => rd.Id.Equals(suggestedRule.RuleDefinitionId, StringComparison.OrdinalIgnoreCase));

                if (ruleDefinition == null)
                {
                    return new QualityRule
                    {
                        Id = suggestedRule.RuleDefinitionId,
                        Label = suggestedRule.RuleDefinitionId,
                        Note = suggestedRule.SuggestionReason,
                        Color = suggestedRule.Color,
                        Conditions = new List<RuleConditionCompound>()
                    };
                }

                var qualityRule = new QualityRule
                {
                    Id = ruleDefinition.Id,
                    Label = ruleDefinition.Label,
                    Note = suggestedRule.SuggestionReason,
                    Color = ruleDefinition.Color,
                    Conditions = MapParametersToConditions(suggestedRule.SuggestedConditions, ruleDefinition)
                };

                return qualityRule;
            }

            public static List<RuleConditionCompound> MapParametersToConditions(JsonElement parameters, RuleDefinition ruleDefinition)
            {
                var conditions = new List<RuleConditionCompound>();
                if (ruleDefinition.Conditions == null) return conditions;

                foreach (var conditionDef in ruleDefinition.Conditions)
                {
                    parameters.TryGetProperty(conditionDef.Id, out var suggestedValue);

                    switch (conditionDef.Type.ToLowerInvariant())
                    {
                        case "text":
                            conditions.Add(new RuleConditionText
                            {
                                Id = conditionDef.Id,
                                Label = conditionDef.Label,
                                Value = suggestedValue.ValueKind == JsonValueKind.String ? suggestedValue.GetString() : null
                            });
                            break;

                        case "number":
                            conditions.Add(new RuleConditionNumber
                            {
                                Id = conditionDef.Id,
                                Label = conditionDef.Label,
                                Value = suggestedValue.ValueKind == JsonValueKind.Number ? suggestedValue.GetDouble() : (double?)null
                            });
                            break;

                        case "date":
                            conditions.Add(new RuleConditionDate
                            {
                                Id = conditionDef.Id,
                                Label = conditionDef.Label,
                                Value = suggestedValue.ValueKind == JsonValueKind.String ? suggestedValue.GetString() : null
                            });
                            break;

                        case "select":
                            conditions.Add(new RuleConditionSelect
                            {
                                Id = conditionDef.Id,
                                Label = conditionDef.Label,
                                Value = suggestedValue.ValueKind == JsonValueKind.String ? suggestedValue.GetString() : null,
                                Options = conditionDef.Options?.Select(o => new Option { Id = o.Id, Label = o.Label }).ToList() ?? new List<Option>()
                            });
                            break;

                        case "radio":
                            conditions.Add(new RuleConditionRadio
                            {
                                Id = conditionDef.Id,
                                Label = conditionDef.Label,
                                Value = suggestedValue.ValueKind == JsonValueKind.String ? suggestedValue.GetString() : null,
                                Options = conditionDef.Options?.Select(o => new Option { Id = o.Id, Label = o.Label }).ToList() ?? new List<Option>()
                            });
                            break;

                        case "check":
                            var checkCondition = new RuleConditionCheck
                            {
                                Id = conditionDef.Id,
                                Label = conditionDef.Label,
                                Value = new List<string>(),
                                Options = new List<Option>()
                            };

                            if (suggestedValue.ValueKind == JsonValueKind.Object)
                            {
                                if (suggestedValue.TryGetProperty("value", out var valueElement) && valueElement.ValueKind == JsonValueKind.Array)
                                {
                                    checkCondition.Value = JsonSerializer.Deserialize<List<string>>(valueElement.GetRawText()) ?? new List<string>();
                                }
                                if (suggestedValue.TryGetProperty("options", out var optionsElement) && optionsElement.ValueKind == JsonValueKind.Array)
                                {
                                    checkCondition.Options = JsonSerializer.Deserialize<List<Option>>(optionsElement.GetRawText()) ?? new List<Option>();
                                }
                            }
                            conditions.Add(checkCondition);
                            break;
                    }
                }

                return conditions;
            }
        }
     
}
