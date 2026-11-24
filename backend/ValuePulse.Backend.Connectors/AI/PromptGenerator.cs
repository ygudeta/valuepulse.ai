using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Models.Graph;

namespace ValuePulse.Backend.Connectors.AI
{
    public static class PromptGenerator
    {
        public static string GenerateTableSummaryPrompt(UnifiedTable table)
        {
            var sb = new StringBuilder();

            sb.AppendLine();
            sb.AppendLine($"Table Name: {table.Name}");
            sb.AppendLine($"Schema: {table.Schema}");
            sb.AppendLine($"Database: {table.Database}");
            sb.AppendLine($"Type: {table.Type}");
            if (table.RowCount.HasValue) sb.AppendLine($"Row Count: {table.RowCount}");
            if (table.SizeInBytes.HasValue) sb.AppendLine($"Size (bytes): {table.SizeInBytes}");
            if (table.CreatedAt.HasValue) sb.AppendLine($"Created At: {table.CreatedAt.Value:yyyy-MM-dd}");
            if (table.LastModifiedAt.HasValue) sb.AppendLine($"Last Modified: {table.LastModifiedAt.Value:yyyy-MM-dd}");
            sb.AppendLine($"Source System: {table.SourceSystem}");

            sb.AppendLine();

            return sb.ToString();
        }

        public static string GenerateColumnDescriptionPrompt(UnifiedTable table, UnifiedColumn column)
        {
            var sb = new StringBuilder();

            sb.AppendLine("You are a data analyst. Given the table and column metadata below, write a short and human-friendly description of what the column likely represents.");
            sb.AppendLine();
            sb.AppendLine($"Table: {table.Name}");
            sb.AppendLine($"Schema: {table.Schema}");
            sb.AppendLine($"Database: {table.Database}");
            sb.AppendLine($"Source System: {table.SourceSystem}");
            sb.AppendLine();
            sb.AppendLine("Column:");
            sb.AppendLine($"- Name: {column.Name}");
            sb.AppendLine($"- Data Type: {column.DataType}");
            if (column.IsNullable.HasValue) sb.AppendLine($"- Nullable: {column.IsNullable}");
            if (column.IsPrimaryKey.HasValue) sb.AppendLine($"- Primary Key: {column.IsPrimaryKey}");
            if (column.IsForeignKey.HasValue) sb.AppendLine($"- Foreign Key: {column.IsForeignKey}");
            if (column.OrdinalPosition.HasValue) sb.AppendLine($"- Position: {column.OrdinalPosition}");
            if (!string.IsNullOrEmpty(column.DefaultValue)) sb.AppendLine($"- Default: {column.DefaultValue}");

            sb.AppendLine();
            sb.AppendLine("Return only a one-sentence description in plain English.");

            return sb.ToString();
        }

        public static string GenerateTableWithColumnDescriptionsPrompt(UnifiedTable table)
        {
            var sb = new StringBuilder();

            sb.AppendLine("You are a data analyst. Given the table and its columns, write:");
            sb.AppendLine("1. A short summary of what the table represents.");
            sb.AppendLine("2. A short, clear description of what each column means.");
            sb.AppendLine();
            sb.AppendLine($"Table: {table.Name}");
            sb.AppendLine($"Schema: {table.Schema}");
            sb.AppendLine($"Database: {table.Database}");
            sb.AppendLine($"Type: {table.Type}");
            sb.AppendLine($"Source System: {table.SourceSystem}");
            sb.AppendLine();

            sb.AppendLine("Columns:");
            foreach (var col in table.Columns.OrderBy(c => c.OrdinalPosition ?? int.MaxValue))
            {
                sb.Append($"- {col.Name} ({col.DataType}");
                if (col.IsNullable == true) sb.Append(", nullable");
                if (col.IsPrimaryKey == true) sb.Append(", primary key");
                if (col.IsForeignKey == true) sb.Append(", foreign key");
                sb.AppendLine(")");
            }

            sb.AppendLine();
            sb.AppendLine("Respond in this format:");
            sb.AppendLine();
            sb.AppendLine("Table Description:");
            sb.AppendLine("<your summary>");
            sb.AppendLine();
            sb.AppendLine("Column Descriptions:");
            sb.AppendLine("- <column1>: <description>");
            sb.AppendLine("- <column2>: <description>");
            sb.AppendLine("...");

            return sb.ToString();
        }

        public static string GenerateBatchColumnDescriptionPromptJson(List<UnifiedColumn> columns)
        {
            var sb = new StringBuilder();

            sb.AppendLine("You are a data analyst. Given the following database columns, provide a brief one-sentence description for each column.");
            sb.AppendLine();
            sb.AppendLine("Columns:");

            foreach (var col in columns.OrderBy(c => c.OrdinalPosition ?? int.MaxValue))
            {
                sb.Append($"- {col.Name} ({col.DataType}");

                var flags = new List<string>();
                if (col.IsPrimaryKey == true) flags.Add("pk");
                if (col.IsForeignKey == true) flags.Add("fk");
                if (col.IsNullable == true) flags.Add("nullable");

                if (flags.Count > 0) sb.Append(", " + string.Join(", ", flags));
                sb.AppendLine(")");
            }

            sb.AppendLine();
            sb.AppendLine("Respond ONLY with a JSON object where each key is the column name and the value is the description.");

            return sb.ToString();
        }



        public static void AssignColumnDescriptionsFromJsonResponse(string jsonResponse, List<UnifiedColumn> columns)
        {
            try
            {

                jsonResponse = jsonResponse.Trim();

                // Handle GPT-style markdown formatting: ```json ... ```
                if (jsonResponse.StartsWith("```"))
                {
                    // Remove opening ```json or ```
                    int firstNewline = jsonResponse.IndexOf('\n');
                    if (firstNewline >= 0)
                    {
                        jsonResponse = jsonResponse.Substring(firstNewline + 1);
                    }

                    // Remove closing ```
                    int lastBackticks = jsonResponse.LastIndexOf("```");
                    if (lastBackticks > 0)
                    {
                        jsonResponse = jsonResponse.Substring(0, lastBackticks).Trim();
                    }
                }

                // Step 2: Deserialize cleaned JSON
                var descriptions = JsonSerializer.Deserialize<Dictionary<string, string>>(jsonResponse);

                if (descriptions == null) return;

                // Step 3: Assign to columns
                foreach (var col in columns)
                {
                    if (descriptions.TryGetValue(col.Name, out var desc))
                    {
                        col.Description = desc;
                    }
                }
            }
            catch (JsonException ex)
            {
                Console.WriteLine("❌ JSON parse error:");
                Console.WriteLine(jsonResponse); // Helpful for debugging malformed output
                Console.WriteLine("Error: " + ex.Message);
            }
        }


        #region New Semantic Profiling Methods

        /// <summary>
        /// Generates a prompt for an LLM to create a detailed semantic profile for a batch of columns.
        /// </summary>
        public static string GenerateSemanticProfilePromptJson(List<UnifiedColumn> columns)
        {
            var sb = new StringBuilder();
            sb.AppendLine("You are an expert data architect. Your task is to analyze the provided database columns and generate a detailed semantic profile for each one.");
            sb.AppendLine("Follow this reasoning for each column:");
            sb.AppendLine("1.  **DisplayName**: Create a clean, human-readable name (e.g., 'created_at' becomes 'Created At').");
            sb.AppendLine("2.  **Description**: Write a concise, one-sentence business description.");
            sb.AppendLine("3.  **PrimaryRole**: Determine its main business function. Choose one of: 'Identifier', 'Measure', 'Dimension', 'Time', 'Attribute'.");
            sb.AppendLine("4.  **SuggestedAggregations**: If the role is 'Measure', suggest common aggregations like 'SUM', 'AVG'. If it's an 'Identifier', suggest 'COUNT DISTINCT'. Otherwise, this can be empty.");
            sb.AppendLine("5.  **IsPII**: Carefully check if the column name or type (e.g., 'email', 'ssn') implies it contains Personally Identifiable Information.");
            sb.AppendLine("6.  **Synonyms**: List 2-3 common alternative business terms or phrases for the column.");
            sb.AppendLine("7.  **Tags**: Provide 1-2 relevant business tags (e.g., 'Financial', 'User Engagement', 'Audit').");
            sb.AppendLine();
            sb.AppendLine("Input Columns:");
            foreach (var col in columns.OrderBy(c => c.OrdinalPosition ?? int.MaxValue))
            {
                var flags = new List<string>();
                if (col.IsPrimaryKey == true) flags.Add("pk");
                if (col.IsForeignKey == true) flags.Add("fk");
                sb.AppendLine($"- {col.Name} (Type: {col.DataType}, Flags: {string.Join(", ", flags)})");
            }
            sb.AppendLine();
            sb.AppendLine("Respond ONLY with a valid JSON object where each key is a column name and the value is its complete semantic profile object. Example format:");
            sb.AppendLine(@"
            {
              ""order_id"": {
                ""displayName"": ""Order ID"",
                ""description"": ""The unique identifier for a customer order."",
                ""primaryRole"": ""Identifier"",
                ""suggestedAggregations"": [""COUNT DISTINCT""],
                ""isPII"": false,
                ""synonyms"": [""order number"", ""transaction ID""],
                ""tags"": [""Sales"", ""Transaction""]
              },
              ""order_total_usd"": {
                ""displayName"": ""Order Total (USD)"",
                ""description"": ""The total monetary value of the order in US dollars."",
                ""primaryRole"": ""Measure"",
                ""suggestedAggregations"": [""SUM"", ""AVG""],
                ""isPII"": false,
                ""synonyms"": [""total amount"", ""revenue"", ""order value""],
                ""tags"": [""Financial"", ""Revenue""]
              }
            }");

            return sb.ToString();
        }

        /// <summary>
        /// Parses a JSON response from an LLM and assigns the generated SemanticProfile to each corresponding column.
        /// </summary>
        public static void AssignSemanticProfilesFromJsonResponse(string jsonResponse, List<UnifiedColumn> columns)
        {
            try
            {
                jsonResponse = jsonResponse.Trim();
                if (jsonResponse.StartsWith("```"))
                {
                    int firstNewline = jsonResponse.IndexOf('\n');
                    if (firstNewline >= 0) jsonResponse = jsonResponse.Substring(firstNewline + 1);
                    int lastBackticks = jsonResponse.LastIndexOf("```");
                    if (lastBackticks > 0) jsonResponse = jsonResponse.Substring(0, lastBackticks).Trim();
                }

                var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var profiles = JsonSerializer.Deserialize<Dictionary<string, SemanticProfile>>(jsonResponse, options);

                if (profiles == null) return;

                foreach (var col in columns)
                {
                    if (profiles.TryGetValue(col.Name, out var profile))
                    {
                        col.SemanticProfile = profile;
                    }
                }
            }
            catch (JsonException ex)
            {
                Console.WriteLine("❌ JSON parse error during semantic profile assignment:");
                Console.WriteLine(jsonResponse);
                Console.WriteLine("Error: " + ex.Message);
            }
        }

        #endregion




    }

}
