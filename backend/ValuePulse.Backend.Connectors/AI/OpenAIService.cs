using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.AzureOpenAI;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using Microsoft.Extensions.Options;
using ValuePulse.Backend.Models.API.Explorer;
using ValuePulse.Backend.Models.API.Products;
using ValuePulse.Backend.Models.API.Repository;

namespace ValuePulse.Backend.Connectors.AI
{
    public class OpenAIService
    {
        private readonly IAiChatCompletionClient _chatCompletionClient;
        private readonly IAiModelSelectionResolver _selectionResolver;
        private readonly IAiUsageLogger _usageLogger;
        private readonly AiDefaultProviderOptions _defaults;
        private readonly IAiCallerContext? _caller;

        public OpenAIService(
            IAiChatCompletionClient chatCompletionClient,
            IAiModelSelectionResolver selectionResolver,
            IAiUsageLogger usageLogger,
            IOptions<AiDefaultProviderOptions> defaults,
            IAiCallerContext? caller = null)
        {
            _chatCompletionClient = chatCompletionClient;
            _selectionResolver = selectionResolver;
            _usageLogger = usageLogger;
            _defaults = defaults.Value;
            _caller = caller;
        }

        /// <summary>Every call names its AI component (AI Models page) and runs for a company: fill in the company when the caller didn't.</summary>
        private AiModelRequestContext ForCaller(AiModelRequestContext context)
        {
            if (context.CompanyId is > 0) return context;
            long? company = AiCallScope.CompanyId, user = null;
            if (company is not > 0)
            {
                try { company = _caller?.CompanyId; user = _caller?.UserId; } catch { /* no signed-in user (background work) */ }
            }
            if (company is not > 0) return context;
            return new AiModelRequestContext
            {
                CompanyId = company, UserId = context.UserId ?? user, SessionId = context.SessionId, ThreadId = context.ThreadId,
                ComponentId = context.ComponentId, ComponentName = context.ComponentName, TierKey = context.TierKey, MaxTokens = context.MaxTokens,
                ProviderId = context.ProviderId, ProviderKind = context.ProviderKind, ModelId = context.ModelId, DeploymentName = context.DeploymentName,
                Endpoint = context.Endpoint, ApiKey = context.ApiKey, ProviderSettings = context.ProviderSettings,
            };
        }

        /// <summary>Chat completion for a named AI component; the model is picked by Ai:Routing / company settings.</summary>
        public Task<string> GetChatCompletionForComponentAsync(string prompt, string componentId, CancellationToken cancellationToken = default) =>
            GetChatCompletionAsync(prompt, new AiModelRequestContext { ComponentId = componentId }, cancellationToken);

        /// <summary>Deterministic variant of <see cref="GetChatCompletionForComponentAsync"/>.</summary>
        public Task<string> GetChatCompletionDeterministicForComponentAsync(string prompt, string componentId, CancellationToken cancellationToken = default) =>
            GetChatCompletionDeterministicAsync(prompt, new AiModelRequestContext { ComponentId = componentId }, cancellationToken);

        public Task<string> GetChatCompletionAsync(string prompt, AiModelRequestContext context, CancellationToken cancellationToken = default, Func<string, Task>? onDelta = null) =>
            GetCachedChatCompletionAsync(null, prompt, context, cancellationToken, onDelta);

        /// <summary>A completion whose first part (<paramref name="cachePrefix"/>: a schema, rules) is shared by many calls and
        /// cached by providers that support it; <paramref name="prompt"/> is the part that changes.</summary>
        public async Task<string> GetCachedChatCompletionAsync(string? cachePrefix, string prompt, AiModelRequestContext context, CancellationToken cancellationToken = default, Func<string, Task>? onDelta = null)
        {
            var resolvedContext = await _selectionResolver.ResolveChatAsync(ForCaller(context), cancellationToken);
            try
            {
                var result = await _chatCompletionClient.CompleteAsync(
                    new AiChatCompletionRequest
                    {
                        Prompt = prompt,
                        CachePrefix = cachePrefix,
                        MaxTokens = resolvedContext.MaxTokens ?? _defaults.MaxTokens, // caller value, or the admin override from AI Models
                        Temperature = _defaults.Temperature,
                        TopP = _defaults.TopP,
                        OnDelta = onDelta,
                    },
                    resolvedContext,
                    cancellationToken);

                await _usageLogger.LogAsync(new AiUsageLogEntry
                {
                    Context = resolvedContext,
                    Usage = result.Usage,
                    LatencyMs = result.LatencyMs,
                    Succeeded = true
                }, cancellationToken);

                return result.Text;
            }
            catch (Exception ex)
            {
                await _usageLogger.LogAsync(new AiUsageLogEntry
                {
                    Context = resolvedContext,
                    Succeeded = false,
                    ErrorCode = ex.GetType().Name
                }, cancellationToken);
                throw;
            }
        }

        /// <summary>A completion that also reads files (dashboard screenshots, PDFs): images and PDFs go with the prompt.</summary>
        public async Task<string> GetChatCompletionWithAttachmentsAsync(string prompt, List<AiAttachment> attachments, AiModelRequestContext context, CancellationToken cancellationToken = default)
        {
            var resolvedContext = await _selectionResolver.ResolveChatAsync(ForCaller(context), cancellationToken);
            try
            {
                var result = await _chatCompletionClient.CompleteAsync(new AiChatCompletionRequest
                {
                    Prompt = prompt,
                    MaxTokens = resolvedContext.MaxTokens ?? _defaults.MaxTokens,
                    Temperature = _defaults.Temperature,
                    TopP = _defaults.TopP,
                    Attachments = attachments,
                }, resolvedContext, cancellationToken);
                await _usageLogger.LogAsync(new AiUsageLogEntry { Context = resolvedContext, Usage = result.Usage, LatencyMs = result.LatencyMs, Succeeded = true }, cancellationToken);
                return result.Text;
            }
            catch (Exception ex)
            {
                await _usageLogger.LogAsync(new AiUsageLogEntry { Context = resolvedContext, Succeeded = false, ErrorCode = ex.GetType().Name }, cancellationToken);
                throw;
            }
        }

        public async Task<string> GetChatCompletionDeterministicAsync(string prompt, AiModelRequestContext context, CancellationToken cancellationToken = default)
        {
            const long deterministicSeed = 42;
            var resolvedContext = await _selectionResolver.ResolveChatAsync(ForCaller(context), cancellationToken);
            try
            {
                var result = await _chatCompletionClient.CompleteAsync(
                    new AiChatCompletionRequest
                    {
                        Prompt = prompt,
                        MaxTokens = resolvedContext.MaxTokens ?? _defaults.MaxTokens,
                        Temperature = 0d,
                        TopP = 1d,
                        Seed = deterministicSeed
                    },
                    resolvedContext,
                    cancellationToken);

                await _usageLogger.LogAsync(new AiUsageLogEntry
                {
                    Context = resolvedContext,
                    Usage = result.Usage,
                    LatencyMs = result.LatencyMs,
                    Succeeded = true
                }, cancellationToken);

                return result.Text;
            }
            catch (Exception ex)
            {
                await _usageLogger.LogAsync(new AiUsageLogEntry
                {
                    Context = resolvedContext,
                    Succeeded = false,
                    ErrorCode = ex.GetType().Name
                }, cancellationToken);
                throw;
            }
        }

        /// <summary>
        /// Generates a KPI-aware, business-focused description for a RepositoryBase (Asset) data product.
        /// Uses column definitions and classifications to guide the description.
        /// </summary>
        //public async Task<string> GenerateProductDescriptionAsync(RepositoryBase repository)
        //{
        //    var promptBuilder = new StringBuilder();

        //    promptBuilder.AppendLine("You are an AI assistant at Valuepulse.ai that writes KPI-aware business descriptions for enterprise data tables.");
        //    promptBuilder.AppendLine("Your task is to generate a concise, professional description for this data product.");
        //    promptBuilder.AppendLine("Focus on the business value, KPIs supported, and typical use cases. Avoid technical jargon, column names, or SQL details.");
        //    promptBuilder.AppendLine("Keep the description concise: 2–4 sentences (~6 lines maximum).");

        //    promptBuilder.AppendLine("\n--- Data Product Metadata ---");
        //    promptBuilder.AppendLine($"Repository Name: {repository.Name}");
        //    promptBuilder.AppendLine($"Repository Type: {repository.Type}");
        //    if (!string.IsNullOrWhiteSpace(repository.Path))
        //        promptBuilder.AppendLine($"Path: {repository.Path}");
        //    if (repository.Platform != null)
        //        promptBuilder.AppendLine($"Platform: {repository.Platform.Label}");
        //    promptBuilder.AppendLine("---------------------------\n");

        //    // Lightly include column classifications to guide AI
        //    if (repository.Definitions?.Any() ?? false)
        //    {
        //        var colHints = repository.Definitions
        //            .Take(6) // limit to top 6 to avoid overwhelming
        //            .Select(d => $"{d.Classification?.Semantic?.Label ?? "Unknown"} ({d.Classification?.Attribute?.Label ?? d.Type.ToString()})");
        //        promptBuilder.AppendLine($"Example column types: {string.Join(", ", colHints)}");
        //    }

        //    promptBuilder.AppendLine("\nGenerated Description:");
        //    promptBuilder.AppendLine("Format as 2–4 concise sentences describing:");
        //    promptBuilder.AppendLine("✅ What data is stored");
        //    promptBuilder.AppendLine("✅ Which KPIs or business outcomes it supports");
        //    promptBuilder.AppendLine("✅ Typical use cases or questions answered by this product");

        //    // Example patterns
        //    promptBuilder.AppendLine("\n--- Example Patterns ---");
        //    promptBuilder.AppendLine("Sales Table: 'The table contains detailed sales orders by customer, product, and date. It supports KPIs such as total revenue, average order value (AOV), and sales growth.'");
        //    promptBuilder.AppendLine("Customer Table: 'The table stores customer profiles and interactions. It drives KPIs like customer acquisition, retention, churn, and customer lifetime value (CLV).'");

        //    return await GetChatCompletionAsync(promptBuilder.ToString());
        //}


        public async Task<ProductAiGenerationResult> GenerateProductDescriptionAsync(RepositoryBase repository)
        {
            var pathInfo = !string.IsNullOrWhiteSpace(repository.Path)
                ? $"Path: {repository.Path}\n"
                : string.Empty;

            var platformInfo = repository.Platform != null
                ? $"Platform: {repository.Platform.Label}\n"
                : string.Empty;

            var definitionInfo = string.Empty;
            if (repository.Definitions?.Any() ?? false)
            {
                var colHints = repository.Definitions
                    .Take(6)
                    .Select(d => $"{d.Classification?.Semantic?.Label ?? "Unknown"} ({d.Classification?.Attribute?.Label ?? d.Type.ToString()})");
                definitionInfo = $"Example column types: {string.Join(", ", colHints)}\n";
            }

            var prompt = $@"
You are a business data product assistant inside Valuepulse.ai.

Your goal is to generate two business-friendly fields for an asset data product:
1. A short executive description.
2. A short chat guidance sentence that tells users what kinds of questions they can ask.

Rules for ""description"":
- 130 to 150 characters.
- Start with an action verb such as Unifies, Tracks, Monitors, Consolidates, Enables.
- Say what the data covers and what it is used for, in the language of its own domain (sport, healthcare, chemistry,
  education, finance, retail, community...). Infer the domain from the names and attributes.
- Mention an outcome only when it fits that domain (a race result, a diagnosis, a test score, a loan default). Never
  force commercial terms (revenue, growth, churn, margin, sales, ROI) onto data that is not commercial.
- Write names as ordinary words (""molecules and atoms""), never raw identifiers in capitals or with underscores.
- Avoid technical dataset words like table, column, schema, join.

Rules for ""chatContext"":
- 90 to 150 characters.
- Start with ""Ask about"".
- Name 2 or 3 themes or analytical questions users can explore, in the domain's own terms.
- Make it sound natural for an analyst or business user chatting with this product.
- Avoid technical implementation details.

Product metadata:
Product Name: {repository.Name}
Type: {repository.Type}
{pathInfo}{platformInfo}{definitionInfo}

Return valid JSON only with exactly this shape:
{{
  ""description"": ""..."",
  ""chatContext"": ""...""
}}";

            return await GenerateProductAiResultAsync(prompt);
        }

        public async Task<ProductAiGenerationResult> GenerateProduct360DescriptionAsync(IEnumerable<RepositoryBase> repositories)
        {
            var componentContext = string.Join("\n---\n", repositories.Select(repo =>
                $"- Name: {repo.Name}\n  Type: {repo.Type}\n  Platform: {repo.Platform?.Label ?? "Unknown"}\n" +
                (repo.Definitions?.Any() == true
                    ? $"  Key Attributes: {string.Join(", ", repo.Definitions.Take(3).Select(d => d.Classification?.Semantic?.Label))}"
                    : string.Empty)
            ));

            var prompt = $@"
You are a business data product assistant inside Valuepulse.ai.

Your goal is to generate two business-friendly fields for a 360 product composed of multiple sources:
1. A short executive description.
2. A short chat guidance sentence that tells users what kinds of cross-source questions they can ask.

Rules for ""description"":
- 130 to 150 characters.
- Start with an action verb such as Unifies, Tracks, Monitors, Consolidates, Enables.
- Say what the combined data covers and what it lets people analyse, in the language of its own domain (sport,
  healthcare, chemistry, education, finance, retail, community...). Infer the domain from the sources.
- Mention an outcome only when it fits that domain. Never force commercial terms (revenue, growth, churn, margin,
  sales, ROI) onto data that is not commercial.
- Write names as ordinary words (""molecules, atoms and bonds""), never raw identifiers in capitals or with underscores.
- Avoid technical dataset words like table, column, schema, join.

Rules for ""chatContext"":
- 90 to 150 characters.
- Start with ""Ask about"".
- Mention 2 or 3 themes users can explore across the combined data, in the domain's own terms.
- Make it sound natural for a business chat experience.
- Avoid technical implementation details.

Component data sources:
{componentContext}

Return valid JSON only with exactly this shape:
{{
  ""description"": ""..."",
  ""chatContext"": ""...""
}}";

            return await GenerateProductAiResultAsync(prompt);
        }

        /// <summary>
        /// Generates a description for a '360' data product.
        /// This method is the specialist for products where kit = "360".
        /// </summary>
        private static AiModelRequestContext Component(string id, string name, string tier) =>
            new() { ComponentId = id, ComponentName = name, TierKey = tier };

        public async Task<string> GenerateProductDescriptionAsync(ProductThreeSixtyCreatePayload payload, string kit)
        {
            var promptBuilder = new StringBuilder();
            promptBuilder.AppendLine("You are a helpful data product manager writing for a data catalog.");
            promptBuilder.AppendLine("Your task is to write a concise and professional 'note' (description) for the following '360' data product. A '360' product is a logical, composite view that combines multiple underlying data assets.");
            promptBuilder.AppendLine("The description should explain its purpose and value based on the metadata provided. Keep it to 2-3 sentences.");
            promptBuilder.AppendLine("\n--- Data Product Metadata ---");
            promptBuilder.AppendLine($"Product Name: {payload.Name}");
            promptBuilder.AppendLine($"Product Type: {kit}");
            promptBuilder.AppendLine($"Business Domain (Department ID): {payload.Department}");
            promptBuilder.AppendLine($"Combines {payload.Assets.Count} underlying data assets.");
            promptBuilder.AppendLine("---------------------------\n");
            promptBuilder.AppendLine("Generated Description:");

            return await GetChatCompletionAsync(promptBuilder.ToString(), Component("product-description-generator", "Product Description Generator", "tier2"));
        }

        /// <summary>
        /// Generates a description for an Explorer Query.
        /// </summary>
        public async Task<string> GenerateExplorerDescriptionAsync(ExplorerCreateModel explorerPayload)
        {
            var promptBuilder = new StringBuilder();
            promptBuilder.AppendLine("You are a helpful data analyst writing for a shared workspace.");
            promptBuilder.AppendLine("Your task is to write a concise and clear 'note' (description) for the following saved SQL query. The description should explain the purpose of the query based on its name and SQL code.");
            promptBuilder.AppendLine("Focus on what business question the query answers.");
            promptBuilder.AppendLine("Keep the description to 1-2 sentences.");
            promptBuilder.AppendLine("\n--- Saved Query Metadata ---");
            promptBuilder.AppendLine($"Query Name: {explorerPayload.Name}");
            promptBuilder.AppendLine($"Data Source: From the '{explorerPayload.Source.From}' with entity ID '{explorerPayload.Source.Entity}'.");
            promptBuilder.AppendLine("SQL Code:");
            promptBuilder.AppendLine("```sql");
            promptBuilder.AppendLine(explorerPayload.Input);
            promptBuilder.AppendLine("```");
            promptBuilder.AppendLine("--------------------------\n");
            promptBuilder.AppendLine("Generated Description:");

            return await GetChatCompletionAsync(promptBuilder.ToString(), Component("explorer-description-generator", "Explorer Description Generator", "tier2"));
        }

        private async Task<ProductAiGenerationResult> GenerateProductAiResultAsync(string prompt)
        {
            var rawResponse = await GetChatCompletionAsync(prompt, Component("product-description-generator", "Product Description Generator", "tier2"));
            return ParseProductAiGenerationResult(rawResponse);
        }

        private static ProductAiGenerationResult ParseProductAiGenerationResult(string rawResponse)
        {
            if (string.IsNullOrWhiteSpace(rawResponse))
            {
                return new ProductAiGenerationResult();
            }

            var json = rawResponse.Trim();
            if (json.StartsWith("```", StringComparison.Ordinal))
            {
                var firstNewline = json.IndexOf('\n');
                if (firstNewline >= 0)
                {
                    json = json[(firstNewline + 1)..];
                }

                var closingFence = json.LastIndexOf("```", StringComparison.Ordinal);
                if (closingFence >= 0)
                {
                    json = json[..closingFence];
                }

                json = json.Trim();
            }

            try
            {
                var result = JsonSerializer.Deserialize<ProductAiGenerationResult>(
                    json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                if (result == null)
                {
                    return new ProductAiGenerationResult();
                }

                result.Description ??= string.Empty;
                result.ChatContext ??= string.Empty;
                return result;
            }
            catch (JsonException)
            {
                return new ProductAiGenerationResult
                {
                    Description = rawResponse.Trim(),
                    ChatContext = string.Empty
                };
            }
        }


    }
}