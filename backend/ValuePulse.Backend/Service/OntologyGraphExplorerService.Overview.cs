using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using ValuePulse.Backend.Connectors.AI;

namespace ValuePulse.Backend.API.Service
{
    /// <summary>What a data product holds, for "tell me about the data": its entities, how they relate, and where to start.</summary>
    public sealed class ProductOverview
    {
        public bool Success { get; set; }
        /// <summary>Set when the question is about one table or column: the schema tools answer it instead.</summary>
        public bool Specific { get; set; }
        public string Error { get; set; }
        public string Summary { get; set; }
        public List<OverviewEntity> Entities { get; set; } = new();
        public List<OverviewLink> Links { get; set; } = new();
        public List<string> Questions { get; set; } = new();
    }

    public sealed class OverviewEntity
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string Table { get; set; }
        public long? Rows { get; set; }
        public int Columns { get; set; }
    }

    public sealed class OverviewLink
    {
        public string From { get; set; }
        public string Verb { get; set; }
        public string To { get; set; }
    }

    public partial class OntologyGraphExplorerService
    {
        private static readonly AiModelRequestContext OverviewLlm = new()
        {
            ComponentId = "pulseiq-product-overview",
            ComponentName = "PulseIQ product overview",
            TierKey = "tier3",
        };

        // questions about one table, its columns or sample rows go to the schema tools
        private static readonly Regex SpecificAsk = new(@"\b(sample|rows? of|columns? (of|in)|describe|schema of|profile|fields? (of|in))\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public async Task<ProductOverview> DescribeProductAsync(string productId, string question, CancellationToken ct = default)
        {
            var o = new ProductOverview();
            try
            {
                await UseViewerAsync(productId);
                var ontology = await _arango.GetOntologyByProductIdAsync(productId);
                if (ontology?.Content?.Entities == null) return Fail("This product has no ontology yet.");
                var catalogKey = $"sql-engine-catalog:{productId}:{(_viewerIsOwner ? "o" : "r")}:{ontology.Version}";
                if (!_cache.TryGetValue(catalogKey, out Catalog catalog) || catalog == null)
                {
                    catalog = await BuildCatalogAsync(ontology.Content);
                    _cache.Set(catalogKey, catalog, TimeSpan.FromMinutes(10));
                }
                if (catalog.Entities.Count == 0) return Fail("None of this ontology's entities are mapped to data yet.");

                // the question without its "@Product name" mention; a question about one table or entity ("describe the cards
                // table") isn't a product overview
                var product = long.TryParse(productId, out var pid) ? await _dbContext.Products.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pid, ct) : null;
                var q = question ?? "";
                if (!string.IsNullOrWhiteSpace(product?.Name)) q = Regex.Replace(q, "@?" + Regex.Escape(product.Name), " ", RegexOptions.IgnoreCase);
                q = q.Trim();
                var names = catalog.Entities.SelectMany(e => new[] { e.Entity.Name, e.TableName?.Split('.').Last().Trim('"', '`', '[', ']') })
                    .Where(x => !string.IsNullOrWhiteSpace(x) && x.Length > 2);
                if (SpecificAsk.IsMatch(q) || names.Any(x => Regex.IsMatch(q, $@"\b{Regex.Escape(x)}\b", RegexOptions.IgnoreCase) && !Regex.IsMatch(q, @"\b(data|database|product|tables)\b", RegexOptions.IgnoreCase)))
                {
                    o.Specific = true;
                    return o;
                }

                o.Entities = catalog.Entities.Select(e => new OverviewEntity
                {
                    Name = e.Entity.Name,
                    Description = Trim(e.Entity.Description, 160),
                    Table = e.TableName?.Split('.').Last().Trim('"', '`', '[', ']'),
                    Rows = e.Columns.Select(c => c.DataProfile?.Rows).Where(r => r.HasValue).Select(r => r.Value).DefaultIfEmpty().Max() is long r and > 0 ? r : null,
                    Columns = e.Columns.Count(c => !e.Hidden.Contains(c.Name)),
                }).OrderByDescending(e => e.Rows ?? 0).ToList();
                o.Links = catalog.Links.Select(l => new OverviewLink { From = l.From.Entity.Name, Verb = l.Verb, To = l.To.Entity.Name })
                    .GroupBy(l => (l.From, l.To)).Select(g => g.First()).ToList();

                // a few sentences and starter questions in the product's own terms; the facts above stand without them
                var facts = new StringBuilder();
                if (!string.IsNullOrWhiteSpace(ontology.Content.Domain)) facts.AppendLine($"Domain: {ontology.Content.Domain}");
                if (!string.IsNullOrWhiteSpace(product?.Name)) facts.AppendLine($"Product: {product.Name}");
                if (!string.IsNullOrWhiteSpace(product?.Note)) facts.AppendLine($"Product description: {Trim(product.Note, 400)}");
                if (!string.IsNullOrWhiteSpace(ontology.Content.Description)) facts.AppendLine($"Ontology description: {Trim(ontology.Content.Description, 400)}");
                facts.AppendLine("Entities (name | rows | description):");
                foreach (var e in o.Entities) facts.AppendLine($"- {e.Name} | {(e.Rows is long n ? n.ToString("N0") : "?")} | {e.Description}");
                facts.AppendLine("Relationships:");
                foreach (var l in o.Links) facts.AppendLine($"- {l.From} {l.Verb} {l.To}");
                var prompt = $@"Someone asked about a data product: ""{q.Trim()}"". Using only the facts below:
1. Write 2-3 plain sentences: what the data covers, its main entities and how they connect, and the scale (largest entities' row counts).
2. Suggest 4 questions this data can answer, specific to it (use its entities, not generic ones), each under 12 words.
No preamble.

{facts}
Return ONLY JSON: {{""summary"": ""..."", ""questions"": [""..."", ""..."", ""..."", ""...""]}}";
                try
                {
                    var raw = await _openAi.GetChatCompletionAsync(prompt, OverviewLlm, ct);
                    using var doc = JsonDocument.Parse(ExtractJsonObject(raw) ?? "{}");
                    if (doc.RootElement.TryGetProperty("summary", out var s)) o.Summary = s.GetString()?.Trim();
                    if (doc.RootElement.TryGetProperty("questions", out var qs) && qs.ValueKind == JsonValueKind.Array)
                        o.Questions = qs.EnumerateArray().Select(x => x.GetString()?.Trim()).Where(x => !string.IsNullOrWhiteSpace(x)).Take(4).ToList();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogInformation(ex, "Product overview: summary skipped");
                }
                if (string.IsNullOrWhiteSpace(o.Summary))
                    o.Summary = $"This product covers {o.Entities.Count} entities: {string.Join(", ", o.Entities.Take(6).Select(e => e.Name))}{(o.Entities.Count > 6 ? ", …" : "")}.";
                if (o.Questions.Count == 0 && o.Links.Count > 0)
                    o.Questions = o.Links.Take(3).Select(l => $"How many {l.To} per {l.From}?").ToList();
                o.Success = true;
                return o;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Product overview failed for product {Product}", productId);
                return Fail("The product overview failed: " + Trim(ex.Message, 200));
            }

            ProductOverview Fail(string error) { o.Error = error; return o; }
        }
    }
}
