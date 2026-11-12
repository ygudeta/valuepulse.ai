using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Valuepulse.Backend.Agents.Agents.Dashboard;
using Valuepulse.Backend.Agents.Tools.Helpers;
using ValuePulse.Backend.Connectors.AI;
using ValuePulse.Backend.Models.Graph;

namespace Valuepulse.Backend.Agents.Tools
{
    public class IconSelectionTool
    {
        private readonly OpenAIService _openAIService;
        private static readonly string CompactIconList = IconLibrary.GetCompactIconListForPrompt();

        private static readonly string[] KpiPalette = {
            "#6366F1", "#10B981", "#F59E0B", "#F43F5E",
            "#3B82F6", "#06B6D4", "#8B5CF6", "#EC4899",
            "#14B8A6", "#F97316", "#84CC16", "#A855F7"
        };

        public IconSelectionTool(OpenAIService openAIService)
        {
            _openAIService = openAIService;
        }

        /// <summary>
        /// Assigns semantically relevant icons to KPI components via an LLM call.
        /// Non-KPI components are returned unchanged. If the LLM call fails, existing icons are preserved.
        /// </summary>
        public async Task<List<ChartComponent>> AssignIconsAsync(
            List<ChartComponent> components,
            string dashboardTitle = null,
            AiModelRequestContext aiContext = null)
        {
            if (components == null || !components.Any())
                return components;

            var kpiEntries = new List<(int Index, ChartComponent Component)>();
            for (int i = 0; i < components.Count; i++)
            {
                if (string.Equals(components[i].Type, "kpi", StringComparison.OrdinalIgnoreCase))
                    kpiEntries.Add((i, components[i]));
            }

            if (!kpiEntries.Any())
                return components;

            // Assign distinct colors by position -- runs unconditionally, zero latency
            for (int i = 0; i < kpiEntries.Count; i++)
                ApplyOptionKey(kpiEntries[i].Component, "color", KpiPalette[i % KpiPalette.Length]);

            try
            {
                var prompt = BuildPrompt(kpiEntries, dashboardTitle);
                var rawResponse = aiContext != null
                    ? await _openAIService.GetChatCompletionAsync(prompt, aiContext)
                    : await _openAIService.GetChatCompletionForComponentAsync(prompt, "icon-selection-tool");
                var iconMap = ParseResponse(rawResponse);

                foreach (var (index, component) in kpiEntries)
                {
                    if (iconMap.TryGetValue(index.ToString(), out var hint))
                    {
                        var fullIconId = IconLibrary.FindIconByHint(hint);
                        ApplyOptionKey(component, "symbol", fullIconId);
                    }
                }
            }
            catch
            {
                // Silently keep existing icons -- never break the pipeline
            }

            return components;
        }

        public async Task<List<KPIVertex>> AssignIconsToKpisAsync(List<KPIVertex> kpis, string tableTitle = null)
        {
            if (kpis == null || !kpis.Any())
                return kpis;

            for (int i = 0; i < kpis.Count; i++)
                kpis[i].Color = KpiPalette[i % KpiPalette.Length];

            try
            {
                var prompt = BuildKpiPrompt(kpis, tableTitle);
                var rawResponse = await _openAIService.GetChatCompletionForComponentAsync(prompt, "icon-selection-tool");
                var iconMap = ParseResponse(rawResponse);

                for (int i = 0; i < kpis.Count; i++)
                {
                    if (iconMap.TryGetValue(i.ToString(), out var hint))
                        kpis[i].Icon = IconLibrary.FindIconByHint(hint);
                }
            }
            catch
            {
                // Silently keep existing icons -- never break the pipeline
            }

            return kpis;
        }

        /// <summary>
        /// Assigns a stable palette color from <paramref name="stableKey"/> and an LLM-picked icon from the same library as KPIs.
        /// </summary>
        public async Task AssignIconAndColorToTableAsync(TableVertex table, string summary, string? friendlyName = null)
        {
            if (table == null)
                return;

            table.Color = PickColorForStableKey(table.Key);

            if (string.IsNullOrWhiteSpace(summary))
                return;

            var physicalTitle = !string.IsNullOrWhiteSpace(table.Name)
                ? table.Name
                : table.FullName ?? "Table";

            try
            {
                var prompt = BuildTableIconPrompt(physicalTitle, friendlyName, summary);
                var rawResponse = await _openAIService.GetChatCompletionForComponentAsync(prompt, "icon-selection-tool");
                var iconMap = ParseResponse(rawResponse);
                if (iconMap.TryGetValue("0", out var hint))
                    table.Icon = IconLibrary.FindIconByHint(hint);
            }
            catch
            {
                // Preserve color; icon stays null for UI fallback
            }
        }

        private static string PickColorForStableKey(string stableKey)
        {
            if (string.IsNullOrEmpty(stableKey))
                return KpiPalette[0];

            unchecked
            {
                int h = 0;
                foreach (var c in stableKey)
                    h = (h * 31) + c;
                var idx = Math.Abs(h) % KpiPalette.Length;
                return KpiPalette[idx];
            }
        }

        private static string BuildTableIconPrompt(string physicalTitle, string? friendlyTitle, string summary)
        {
            var friendlyPart = string.IsNullOrWhiteSpace(friendlyTitle)
                ? ""
                : $", \"friendlyTitle\": \"{Escape(friendlyTitle)}\"";
            var kpiList = $"  \"0\": {{ \"title\": \"{Escape(physicalTitle)}\"{friendlyPart}, \"description\": \"{Escape(summary)}\" }}";
            return $@"You are an icon-matching assistant. Given a data table identifier, optional business-friendly label, and summary, pick the single most semantically relevant icon from the library.

Physical table name: ""{Escape(physicalTitle)}""
{(string.IsNullOrWhiteSpace(friendlyTitle) ? "" : $"Business label: \"{Escape(friendlyTitle)}\"\n")}

# Table (key = index)
{{
{kpiList}
}}

# Available Icons (grouped by category, use the short name as your answer)
{CompactIconList}

# Rules
- Return ONLY a JSON object mapping index ""0"" to the best icon short-name.
- Prefer the business label (friendlyTitle) when present for domain meaning; use the physical name for disambiguation.
- Pick an icon that represents the table's domain or analytical use (e.g. sales -> cart, finance -> bank, events -> calendar).
- Do NOT invent icon names -- only use names from the list above.

# Output (JSON only, no markdown fences)
";
        }

        private string BuildPrompt(List<(int Index, ChartComponent Component)> kpiEntries, string dashboardTitle)
        {
            var kpiList = string.Join("\n", kpiEntries.Select(e =>
                $"  \"{e.Index}\": {{ \"title\": \"{Escape(e.Component.Title)}\", \"insight\": \"{Escape(e.Component.Insight)}\" }}"));

            var contextLine = string.IsNullOrWhiteSpace(dashboardTitle)
                ? ""
                : $"\nDashboard Context: \"{dashboardTitle}\"\n";

            return $@"You are an icon-matching assistant. Given a set of KPI cards and an icon library, pick the single most semantically relevant icon for each KPI.
{contextLine}
# KPIs (key = index)
{{
{kpiList}
}}

# Available Icons (grouped by category, use the short name as your answer)
{CompactIconList}

# Rules
- Return ONLY a JSON object mapping each KPI index to the best icon short-name.
- Pick icons that visually represent the KPI's meaning (e.g. revenue -> cash-multiple, users -> account-group).
- Each KPI must get exactly one icon. Do NOT invent icon names -- only use names from the list above.

# Output (JSON only, no markdown fences)
";
        }

        private string BuildKpiPrompt(List<KPIVertex> kpis, string tableTitle)
        {
            var kpiList = string.Join("\n", kpis.Select((kpi, index) =>
                $"  \"{index}\": {{ \"title\": \"{Escape(kpi.Title)}\", \"description\": \"{Escape(kpi.Description)}\" }}"));

            var contextLine = string.IsNullOrWhiteSpace(tableTitle)
                ? ""
                : $"\nTable Context: \"{tableTitle}\"\n";

            return $@"You are an icon-matching assistant. Given a set of KPIs and an icon library, pick the single most semantically relevant icon for each KPI.
{contextLine}
# KPIs (key = index)
{{
{kpiList}
}}

# Available Icons (grouped by category, use the short name as your answer)
{CompactIconList}

# Rules
- Return ONLY a JSON object mapping each KPI index to the best icon short-name.
- Pick icons that visually represent the KPI's meaning (e.g. revenue -> cash-multiple, users -> account-group).
- Each KPI must get exactly one icon. Do NOT invent icon names -- only use names from the list above.

# Output (JSON only, no markdown fences)
";
        }

        private static Dictionary<string, string> ParseResponse(string raw)
        {
            var json = ExtractJsonBlock(raw);
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                ?? new Dictionary<string, string>();
        }

        private static string ExtractJsonBlock(string text)
        {
            var startIndex = text.IndexOf("```json");
            if (startIndex != -1)
            {
                startIndex += 7;
                var endIndex = text.LastIndexOf("```");
                if (endIndex > startIndex)
                    return text.Substring(startIndex, endIndex - startIndex).Trim();
            }

            var firstBrace = text.IndexOf('{');
            var lastBrace = text.LastIndexOf('}');
            if (firstBrace != -1 && lastBrace > firstBrace)
                return text.Substring(firstBrace, lastBrace - firstBrace + 1).Trim();

            return text;
        }

        private static void ApplyOptionKey(ChartComponent component, string key, string value)
        {
            if (component.Option is Dictionary<string, object> dict)
            {
                dict[key] = value;
            }
            else if (component.Option is JsonElement jsonEl)
            {
                var mutable = JsonSerializer.Deserialize<Dictionary<string, object>>(jsonEl.GetRawText());
                if (mutable != null)
                {
                    mutable[key] = value;
                    component.Option = mutable;
                }
            }
        }

        private static string Escape(string s) =>
            (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ").Replace("\r", "");
    }
}
