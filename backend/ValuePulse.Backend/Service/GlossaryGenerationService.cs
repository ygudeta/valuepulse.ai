using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ValuePulse.Backend.Models.Graph;
using ValuePulse.Backend.Models.Graph.Base;
using ValuePulse.Backend.Models.Graph.DataQuality;
using ValuePulse.Backend.Repository.Graph;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>
    /// A service responsible for generating rich Markdown documentation for data assets
    /// and persisting it in the graph as a GlossaryVertex.
    /// </summary>
    public class GlossaryGenerationService
    {
        private readonly ArangoGraphService _graphHelper;
        private readonly ILogger<GlossaryGenerationService> _logger;

        public GlossaryGenerationService(ArangoGraphService graphHelper, ILogger<GlossaryGenerationService> logger)
        {
            _graphHelper = graphHelper;
            _logger = logger;
        }

        /// <summary>
        /// Main method to orchestrate the generation and saving of a glossary document for a table.
        /// </summary>
        /// <param name="tableId">The _id of the TableVertex to document.</param>
        public async Task GenerateAndSaveGlossaryAsync(string tableId)
        {
            // 1. Fetch all required data in one go
            var assetData = await _graphHelper.GetUnifiedAssetDataForGlossaryAsync(tableId);
            if (assetData?.Table == null)
            {
                _logger.LogWarning($"Could not generate glossary. No asset data found for table ID: {tableId}");
                return;
            }

            // 2. Build the Markdown string from the fetched data
            var markdownBuilder = new StringBuilder();
            BuildHeader(markdownBuilder, assetData);
            BuildOverviewTable(markdownBuilder, assetData);
            BuildKeyColumnsSection(markdownBuilder, assetData);
            BuildFullSchemaSection(markdownBuilder, assetData);

            string newMarkdown = markdownBuilder.ToString();
            string newHash = CalculateHash(newMarkdown);

            // 3. Find the existing glossary or create a new one
            var existingGlossary = await _graphHelper.FindGlossaryForTableAsync(tableId);

            if (existingGlossary != null)
            {
                if (existingGlossary.ContentHash != newHash)
                {
                    _logger.LogInformation($"Updating glossary for table {assetData.Table.FullName} as content has changed.");
                    await _graphHelper.UpdateVertexAsync(existingGlossary.Id, new
                    {
                        MarkdownContent = newMarkdown,
                        ContentHash = newHash,
                        LastGeneratedAt = DateTime.UtcNow
                    });
                }
            }
            else
            {
                _logger.LogInformation($"Creating new glossary for table {assetData.Table.FullName}.");
                var newGlossary = new GlossaryVertex
                {
                    TargetTableId = tableId,
                    TableFullName = assetData.Table.FullName,
                    MarkdownContent = newMarkdown,
                    ContentHash = newHash,
                    LastGeneratedAt = DateTime.UtcNow
                };
                var glossaryId = await _graphHelper.CreateVertexAsync("Glossary", newGlossary);

                // --- THIS IS THE CORRECTED LINE ---
                // Use the specific, self-documenting edge model instead of the generic one.
                await _graphHelper.CreateEdgeAsync("MetadataGraph", "DESCRIBED_BY", new DescribedByEdge { From = tableId, To = glossaryId });
            }
        }

        #region Markdown Builder Helpers

        private void BuildHeader(StringBuilder sb, UnifiedAssetData data)
        {
            sb.AppendLine($"# {data.Table.Type}: {data.Table.FullName}");
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(data.Table.Summary))
            {
                sb.AppendLine($"> 💡 **Introduction:** {data.Table.Summary}");
            }
            else
            {
                sb.AppendLine("> 💡 **Introduction:** No summary comment available for this table.");
            }
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
        }

        private void BuildOverviewTable(StringBuilder sb, UnifiedAssetData data)
        {
            sb.AppendLine("## 📊 Asset Overview");
            sb.AppendLine();
            sb.AppendLine("| Metric | Value |");
            sb.AppendLine("| :--- | :--- |");

            long? rowCount = data.Stats?.LiveRowCount ?? data.Table.RowCount;
            sb.AppendLine($"| **Row Count** | {rowCount:N0} |");

            if (data.Stats?.TableSizeInBytes.HasValue == true)
            {
                sb.AppendLine($"| **Table Size** | {FormatBytes(data.Stats.TableSizeInBytes.Value)} |");
            }
            if (data.Stats?.LastActivityTimestamp.HasValue == true)
            {
                sb.AppendLine($"| **Last Activity** | {data.Stats.LastActivityTimestamp.Value:MMMM dd, yyyy} |");
            }
            sb.AppendLine($"| **Database** | `{data.Table.DataBaseName}` |");
            sb.AppendLine($"| **Schema** | `{data.Table.SchemaName}` |");
            sb.AppendLine();
            sb.AppendLine("---");
            sb.AppendLine();
        }

        private void BuildKeyColumnsSection(StringBuilder sb, UnifiedAssetData data)
        {
            sb.AppendLine("## 🔑 Key Columns");
            sb.AppendLine();
            sb.AppendLine("This section highlights important columns based on their business context, uniqueness, and role.");
            sb.AppendLine();

            var keyColumns = data.Columns
                .OrderByDescending(c => c.Column.IsPrimaryKey)
                .ThenByDescending(c => !string.IsNullOrWhiteSpace(c.Column.BusinessRole))
                .ThenByDescending(c => c.LatestProfile?.Cardinality ?? 0)
                .Take(3)
                .ToList();

            if (!keyColumns.Any())
            {
                sb.AppendLine("_No specific key columns could be automatically identified._");
                return;
            }

            foreach (var item in keyColumns)
            {
                var description = item.Column.Description ?? item.Column.BusinessMeaning ?? "No description provided.";
                sb.AppendLine($"### `{item.Column.Name}`");
                sb.AppendLine($"*_{description}_*");
                if (item.LatestProfile != null)
                {
                    sb.AppendLine($"- **Unique Values:** {item.LatestProfile.DistinctCount:N0} ({item.LatestProfile.Cardinality * 100:F1}%)");
                    sb.AppendLine($"- **Example Values:** {GetExampleValues(item.LatestProfile.FrequentValuesJson)}");
                }
                sb.AppendLine();
            }
            sb.AppendLine("---");
            sb.AppendLine();
        }

        private void BuildFullSchemaSection(StringBuilder sb, UnifiedAssetData data)
        {
            sb.AppendLine("## 📜 Full Schema & Data Quality Profile");
            sb.AppendLine();
            sb.AppendLine("| Column | Data Type | Description | PK/FK | Nullable | Data Quality Notes |");
            sb.AppendLine("| :--- | :--- | :--- | :--- | :--- | :--- |");

            foreach (var item in data.Columns.OrderBy(c => c.Column.OrdinalPosition))
            {
                var pkFk = item.Column.IsPrimaryKey ? "🔑 PK" : (item.Column.IsForeignKey ? $"🔗 FK to `{item.Column.ReferencedTable}`" : "");
                var description = item.Column.Description ?? item.Column.Comment ?? "";
                var dqNotes = GetDQNotes(item.LatestProfile);

                sb.AppendLine($"| **{item.Column.Name}** | `{item.Column.DataType}` | {description} | {pkFk} | {item.Column.IsNullable} | {dqNotes} |");
            }
            sb.AppendLine();
        }

        #endregion

        #region Formatting and Utility Helpers

        private string GetDQNotes(ColumnProfileSnapshotVertex profile)
        {
            if (profile == null) return "Not profiled";

            var notes = new List<string>();
            if (profile.NullPercentage.HasValue && profile.NullPercentage > 0)
            {
                notes.Add($"⚠️ {profile.NullPercentage * 100:F1}% Nulls");
            }
            if (profile.Cardinality.HasValue)
            {
                if (profile.Cardinality == 1.0) notes.Add("✅ Unique");
                else if (profile.Cardinality < 0.05) notes.Add("⬇️ Low Cardinality");
            }

            return notes.Any() ? string.Join(", ", notes) : "✅ Valid";
        }

        private string GetExampleValues(string frequentValuesJson)
        {
            if (string.IsNullOrWhiteSpace(frequentValuesJson)) return "_N/A_";
            try
            {
                using var doc = JsonDocument.Parse(frequentValuesJson);
                var examples = doc.RootElement.EnumerateObject()
                                  .Select(prop => $"`{prop.Name}`")
                                  .Take(3)
                                  .ToList();
                return string.Join(", ", examples);
            }
            catch (JsonException)
            {
                return "_Error parsing examples_";
            }
        }

        private static string FormatBytes(long bytes)
        {
            string[] suf = { "B", "KB", "MB", "GB", "TB" };
            int i;
            double dblSByte = bytes;
            for (i = 0; i < suf.Length && bytes >= 1024; i++, bytes /= 1024)
            {
                dblSByte = bytes / 1024.0;
            }
            return $"{dblSByte:0.##} {suf[i]}";
        }

        private string CalculateHash(string text)
        {
            using var sha256 = SHA256.Create();
            byte[] hashedBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(text));
            return BitConverter.ToString(hashedBytes).Replace("-", "").ToLowerInvariant();
        }

        #endregion
    }
}