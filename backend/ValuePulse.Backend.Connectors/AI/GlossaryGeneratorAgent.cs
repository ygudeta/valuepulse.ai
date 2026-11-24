using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using ValuePulse.Backend.Connectors.Model;
using ValuePulse.Backend.Models.API.Query;

namespace ValuePulse.Backend.Connectors.AI
{
    public class GlossaryGeneratorAgent
    {
        private readonly OpenAIService _openAIService;

        public GlossaryGeneratorAgent(OpenAIService openAIService)
        {
            _openAIService = openAIService ?? throw new ArgumentNullException(nameof(openAIService));
        }

        /// <summary>
        /// Generates a complete, business-friendly glossary entry for an enterprise dataset.
        /// </summary>
        /// <param name="table">The UnifiedTable schema metadata.</param>
        /// <param name="sampleData">A small sample of the table’s data for semantic inference.</param>
        /// <returns>Markdown-formatted business glossary entry.</returns>
        public async Task<string> GenerateGlossaryAsync(UnifiedTable table, QueryResultTable sampleData)
        {
            if (table?.Columns == null || !table.Columns.Any())
                return "Error: Table schema is missing.";

            if (sampleData?.Rows == null || !sampleData.Rows.Any())
                return "Error: Sample data is required for meaningful glossary generation.";

            var schemaJson = JsonSerializer.Serialize(new
            {
                TableName = table.Name,
                Schema = table.Columns.Select(c => new
                {
                    c.Name,
                    c.DataType,
                    c.Classification,
                    c.BusinessRole,
                    c.BusinessMeaning
                }),
                SampleData = new
                {
                    Columns = sampleData.Columns.Select(c => c.Name),
                    Rows = sampleData.Rows.Take(5)
                }
            }, new JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            });

            var prompt = $@"
                            You are an AI business data assistant inside Valuepulse.ai.

                            Your goal is to generate complete, business-friendly glossary entries for enterprise datasets or tables 
                            that come from diverse domains and systems (Databricks, Snowflake, SQL Server, Oracle, etc.).

                            You must produce well-structured, KPI-aware, and business-readable documentation that helps 
                            non-technical users understand the purpose, value, and usage of each dataset.

                            ---

                            ### 🔹 General Goals

                            For every table or dataset:
                            1. Explain what the dataset represents and the business process it supports.
                            2. Highlight the KPIs or business outcomes it influences.
                            3. Describe how it is used in decisions, dashboards, or reporting.
                            4. Use plain, executive language — avoid SQL or technical jargon.
                            5. Include clear structure, consistent formatting, and relatable business context.
                            6. Don't output ```markdown on the output. Output the pure markdown only.

                            ---

                            ### 🔹 Domain Guidance and KPI Focus
                            (Include the provided table below for inference reference)

                            **Sales360 (Revenue & Commerce)** – KPIs: Revenue, AOV, Conversion Rate  
                            **Inventory360 (Operations & Supply Chain)** – KPIs: Inventory Turnover, Stockout Rate  
                            **Customer360 (Customer Experience & Marketing)** – KPIs: Retention Rate, CLV, NPS  
                            **Bookings (Travel / Hospitality)** – KPIs: Occupancy Rate, RevPAR, Cancellation Rate  
                            **Flight360 (Aviation)** – KPIs: On-Time Performance, Delay Rate, Utilization  

                            ---

                            ### 🔹 Input Dataset Context

                            ```json
                            {schemaJson}
                            🔹 Output Format (Markdown)
                            Generate the glossary entry strictly following this structure:

                            🧭 Business Glossary – [{table.Name}]
                            Definition:
                            [Explain what the dataset represents, the business area it supports, and why it matters.]

                            📊 Purpose / Use Cases
                            [List 3–5 practical business use cases using active verbs like monitor, analyze, forecast, optimize.]

                            🧩 Data Domain & Ownership
                            Domain: [Infer the business domain]

                            Owner / Steward: [Suggest the responsible team]

                            Source Systems: [Suggest likely origin systems]

                            🧱 Key Business Attributes
                            Column	Description	Classification
                            [Column Name]	[Short business-friendly description]	[Identifier / Metric / Dimension / PII / Financial]

                            ⚙️ Business Rules
                            [List 2–4 inferred business rules such as data grain, null meaning, or standardization.]

                            📈 KPIs Powered by This Dataset
                            Category	Example KPIs	Description
                            Revenue Performance	Total Revenue, AOV, Margin	Sales growth and profitability
                            Operational Efficiency	On-Time Delivery, Utilization	Process performance
                            Customer Experience	Retention, CLV, NPS	Customer value and loyalty

                            💡 Questions This Dataset Helps Answer
                            “Which channels drive the most profitable sales?”

                            “Which routes have the highest delays?”

                            “What’s the utilization per asset or customer group?”

                            🔗 Linked Assets / Related Datasets
                            [List related dashboards or datasets inferred from keys or domains.]

                            🧠 Related Terms
                            [List 5–10 relevant business terms for discoverability.]

                            🔐 Classification
                            [Assign dataset sensitivity — Public, Internal, Confidential, or PII.]

                            🏁 Summary / Impact Statement
                            [End with a concise executive summary of this dataset’s business value.]

                            “This dataset transforms raw operational data into actionable KPIs that drive better business outcomes.”
                            ";


            var markdownSheet = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "glossary-generator", ComponentName = "Glossary Generator", TierKey = "tier2" });
            return markdownSheet;
        }

        /// <summary>
        /// Generates a complete, holistic business glossary for a "360" product composed of multiple datasets.
        /// </summary>
        /// <param name="productName">The name of the 360-degree product (e.g., "Customer 360").</param>
        /// <param name="tables">A list of UnifiedTable schemas that make up the product.</param>
        /// <param name="sampleDataList">A corresponding list of sample data for each table.</param>
        /// <returns>A single, cohesive Markdown-formatted business glossary for the entire product.</returns>
        public async Task<string> GenerateProduct360GlossaryAsync(string productName, List<UnifiedTable> tables, List<QueryResultTable> sampleDataList)
        {
            if (tables == null || !tables.Any())
                return "Error: Table schema list is missing.";

            // Create a detailed context object for the AI prompt
            var multiTableContext = tables.Select((table, index) => new
            {
                TableName = table.Name,
                Schema = table.Columns.Select(c => new
                {
                    c.Name,
                    c.DataType,
                    c.Classification,
                    c.BusinessRole,
                    c.BusinessMeaning
                }),
                SampleData = sampleDataList.Count > index ? new
                {
                    Columns = sampleDataList[index].Columns.Select(c => c.Name),
                    Rows = sampleDataList[index].Rows.Take(5)
                } : null
            });

            var schemaJson = JsonSerializer.Serialize(multiTableContext, new JsonSerializerOptions
            {
                WriteIndented = true,
                DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
            });

            var prompt = $@"
                    You are an AI business data architect inside Valuepulse.ai.

                    Your goal is to synthesize information from MULTIPLE related datasets to create a single, holistic, and business-friendly glossary for a logical data product (like a 'Customer 360' or 'Sales 360' view).

                    You must analyze how the provided tables work together and produce documentation that explains the combined value and purpose of the entire data product.

                    ---

                    ### 🔹 General Goals

                    For the combined data product:
                    1.  Explain what the complete business entity (e.g., the '360 view') represents and the overarching business process it supports.
                    2.  Infer and highlight the relationships between the datasets.
                    3.  Describe how the combined view is used in strategic decisions, executive dashboards, or advanced analytics.
                    4.  Use plain, executive language — avoid technical jargon.
                    5.  Do not output ```markdown in the response. Output the pure markdown only.

                    ---

                    ### 🔹 Input: Multiple Dataset Contexts

                    ```json
                    {schemaJson}
                    ```

                    ---

                    ### 🔹 Output Format (Markdown)
                    Generate the glossary entry strictly following this structure:

                    🧭 Business Glossary – [{productName}]
                    Definition:
                    [Explain what this consolidated data product represents. Describe the business entity from a 360-degree perspective and why this holistic view is critical.]

                    📊 Purpose / Use Cases
                    [List 3–5 strategic business use cases that are ONLY possible because these datasets are brought together.]

                    🧩 Constituent Data & Ownership
                    Domain: [Infer the overall business domain for the 360 product]
                    
                    Owner / Steward: [Suggest the responsible business unit, e.g., 'Sales Operations']
                    
                    Source Datasets: [List the names of the tables provided in the input.]

                    🧱 Key Business Attributes (from all datasets)
                    Attribute (Table.Column)	Description	Classification
                    [Table1.ColumnA]	[Short business-friendly description]	[Identifier / Metric / PII]
                    [Table2.ColumnB]	[Short business-friendly description]	[Dimension / Financial]

                    ⚙️ Inferred Business Rules & Relationships
                    [List 2–4 inferred rules about how these datasets relate. Example: 'The 'Orders' dataset links to 'Customers' via the 'customer_id' key to calculate lifetime value.']

                    📈 KPIs Powered by This Product
                    Category	Example KPIs	Description
                    [Category 1]	[KPI 1], [KPI 2]	[How these KPIs provide a holistic view]
                    [Category 2]	[KPI 3], [KPI 4]	[How these KPIs measure the overall process]

                    💡 Questions This Product Helps Answer
                    [Provide 3 strategic, high-level questions that require data from multiple tables to answer.]
                    “What is the lifetime value of customers acquired through our latest marketing campaign?”
                    “Which product features are most correlated with high customer satisfaction and retention?”

                    🔗 Linked Assets / Related Datasets
                    [List related dashboards (e.g., 'Executive Sales Dashboard') or downstream data products.]

                    🧠 Related Terms
                    [List 5–10 relevant business terms for the combined concept.]

                    🔐 Classification
                    [Assign an overall sensitivity for the combined product — Public, Internal, Confidential, or PII.]

                    🏁 Summary / Impact Statement
                    [End with a concise executive summary of this data product’s strategic business value.]

                    “This 360-degree product integrates sales, support, and marketing data to provide a complete, actionable view of the entire customer journey, driving strategic decisions on retention and growth.”
                    ";

            var markdownSheet = await _openAIService.GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = "glossary-generator", ComponentName = "Glossary Generator", TierKey = "tier2" });
            return markdownSheet;
        }
    }
}